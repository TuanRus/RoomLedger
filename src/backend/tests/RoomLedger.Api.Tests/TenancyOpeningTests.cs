using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RoomLedger.Api.Tests.Infrastructure;
using RoomLedger.Core.Abstractions;
using RoomLedger.Core.Domain.Enums;

namespace RoomLedger.Api.Tests;

/**
 * Test tích hợp chỉ số điện nước ban đầu kèm ảnh trong hợp đồng: chủ nhà nhập, người thuê chấp nhận hoặc khiếu nại,
 * bắt buộc trước khi mời, và tháng bắt đầu thuê là mốc của chỉ số hằng tháng.
 *
 * @author Tuấn
 * @version 1.0
 */
public class TenancyOpeningTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static string Url(Guid tenancyId, string suffix = "") => $"/api/v1/tenancies/{tenancyId}/opening-readings{suffix}";

    /** Hợp đồng DRAFT đã lưu điều khoản (bắt đầu 2026-08), chưa mời. */
    private async Task<Scenario> DraftAsync()
    {
        var s = await new Scenario(factory).WithRoomAsync();
        s.TenancyId = (await (await s.LandlordClient.PostAsync($"/api/v1/rooms/{s.RoomId}/tenancies", null)).DataAsync())
            .GetProperty("tenancyId").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await s.LandlordClient.PatchJsonAsync($"/api/v1/tenancies/{s.TenancyId}/versions/1/terms", Scenario.ValidTerms)).StatusCode);
        return s;
    }

    /** Hợp đồng ACTIVE (đã mời, người thuê nhận và xác nhận) với chỉ số ban đầu đang chờ người thuê xác nhận. */
    private async Task<Scenario> ActiveAsync(string startDate = "2026-11-01")
    {
        var s = await new Scenario(factory).WithActiveTenancyAsync();
        await factory.WithDbAsync(db => db.TenancyVersions.Where(v => v.TenancyId == s.TenancyId)
            .ExecuteUpdateAsync(u => u.SetProperty(v => v.StartDate, (DateOnly?)DateOnly.Parse(startDate))));
        return s;
    }

    private static async Task<JsonElement> AssertError(HttpResponseMessage res, HttpStatusCode status, string errorCode)
    {
        Assert.Equal(status, res.StatusCode);
        var body = await res.JsonAsync();
        Assert.Equal(errorCode, body.GetProperty("errorCode").GetString());
        return body;
    }

    private async Task<JsonElement> OpeningOfAsync(Scenario s, HttpClient client) =>
        (await (await client.GetAsync($"/api/v1/tenancies/{s.TenancyId}")).DataAsync()).GetProperty("opening");

    [Fact]
    public async Task Invite_WithoutOpeningReadings_Gets409()
    {
        var s = await DraftAsync();

        var res = await s.LandlordClient.PostJsonAsync($"/api/v1/tenancies/{s.TenancyId}/invites", new { email = s.Tenant.Email });

        var body = await AssertError(res, HttpStatusCode.Conflict, "INVALID_STATE");
        Assert.Contains("chỉ số điện nước ban đầu", body.GetProperty("message").GetString());
        Assert.Empty(factory.Events.Published.Where(e => e.DetailType == "InviteCreated" && e.Detail.GetProperty("tenancyId").GetGuid() == s.TenancyId));
    }

    [Fact]
    public async Task Invite_WithOnlyOnePhoto_Gets409()
    {
        var s = await DraftAsync();
        await s.UploadOpeningPhotoAsync("OPENING_ELECTRICITY");

        await AssertError(await s.LandlordClient.PutJsonAsync(Url(s.TenancyId), new { electricity = 10, water = 5 }),
            HttpStatusCode.Conflict, "INVALID_STATE");
        await AssertError(await s.LandlordClient.PostJsonAsync($"/api/v1/tenancies/{s.TenancyId}/invites", new { email = s.Tenant.Email }),
            HttpStatusCode.Conflict, "INVALID_STATE");
    }

    [Theory]
    [InlineData(null, 10)]
    [InlineData(10, null)]
    [InlineData(-1, 10)]
    [InlineData(10, -1)]
    public async Task Set_MissingOrNegative_Gets400(int? electricity, int? water)
    {
        var s = await DraftAsync();

        var res = await s.LandlordClient.PutJsonAsync(Url(s.TenancyId), new { electricity, water });

        await AssertError(res, HttpStatusCode.BadRequest, "VALIDATION_ERROR");
    }

    [Fact]
    public async Task Set_StoresReadings_CopiesPhotosToDerived_AndAllowsInvite()
    {
        var s = await DraftAsync();
        var electricityKey = await s.UploadOpeningPhotoAsync("OPENING_ELECTRICITY");
        var waterKey = await s.UploadOpeningPhotoAsync("OPENING_WATER");

        var res = await s.LandlordClient.PutJsonAsync(Url(s.TenancyId), new { electricity = 1234, water = 56 });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var opening = await res.DataAsync();
        Assert.Equal("2026-08", opening.GetProperty("period").GetString());
        Assert.Equal(1234, opening.GetProperty("electricity").GetInt64());
        Assert.Equal(56, opening.GetProperty("water").GetInt64());
        Assert.Equal("PENDING_CONFIRM", opening.GetProperty("status").GetString());
        Assert.Contains($"/qr/opening/{s.Landlord.Id}/{s.TenancyId}/", opening.GetProperty("electricityPhotoUrl").GetString());
        Assert.Contains($"/qr/opening/{s.Landlord.Id}/{s.TenancyId}/", opening.GetProperty("waterPhotoUrl").GetString());

        // Ảnh được chép sang derived (bền), file incoming bị xóa
        var derived = factory.ObjectStore.Objects.Keys.Where(k => k.Bucket == StorageBucket.Derived && k.Key.StartsWith($"qr/opening/{s.Landlord.Id}/{s.TenancyId}/")).ToList();
        Assert.Equal(2, derived.Count);
        Assert.False(factory.ObjectStore.Objects.ContainsKey((StorageBucket.Incoming, electricityKey)));
        Assert.False(factory.ObjectStore.Objects.ContainsKey((StorageBucket.Incoming, waterKey)));

        // GET hợp đồng trả cùng dữ liệu cho cả chủ nhà lẫn người thuê (sau khi nhận lời mời)
        var detail = await OpeningOfAsync(s, s.LandlordClient);
        Assert.Equal(1234, detail.GetProperty("electricity").GetInt64());
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("disputeKind").ValueKind);
        Assert.Equal(1, await factory.WithDbAsync(db =>
            db.AuditEvents.CountAsync(a => a.TargetId == s.TenancyId && a.EventType == "OPENING_READINGS_SET")));

        Assert.Equal(HttpStatusCode.Created,
            (await s.LandlordClient.PostJsonAsync($"/api/v1/tenancies/{s.TenancyId}/invites", new { email = s.Tenant.Email })).StatusCode);
    }

    [Fact]
    public async Task AiRead_OnAws_IsPendingUntilTheMeterWorkflowStoresTheResult_ThenReturnsTheNumber()
    {
        var s = await DraftAsync();
        var key = await s.UploadOpeningPhotoAsync("OPENING_WATER");

        var pending = await (await s.LandlordClient.PostJsonAsync(Url(s.TenancyId, "/ai-read"), new { kind = "WATER" })).DataAsync();
        Assert.True(pending.GetProperty("available").GetBoolean());
        Assert.True(pending.GetProperty("pending").GetBoolean());

        // meter-persist (state machine) ghi kết quả cho đúng ảnh pending
        Assert.True(await factory.WithDbAsync(db => RoomLedger.Infrastructure.Meters.OpeningAiStore.SaveAsync(db, s.TenancyId,
            new RoomLedger.Infrastructure.Meters.OpeningAiResult(key, true, 86, 0.93m, "rõ", null), default)));

        var done = await (await s.LandlordClient.PostJsonAsync(Url(s.TenancyId, "/ai-read"), new { kind = "WATER" })).DataAsync();
        Assert.False(done.GetProperty("pending").GetBoolean());
        Assert.True(done.GetProperty("readable").GetBoolean());
        Assert.Equal(86, done.GetProperty("value").GetInt64());

        // Ảnh mới thay ảnh cũ: kết quả cũ không còn dùng, lại chờ AI
        await s.UploadOpeningPhotoAsync("OPENING_WATER");
        var again = await (await s.LandlordClient.PostJsonAsync(Url(s.TenancyId, "/ai-read"), new { kind = "WATER" })).DataAsync();
        Assert.True(again.GetProperty("pending").GetBoolean());
    }

    [Fact]
    public async Task AiRead_UnreadableResult_TellsTheLandlordToTypeTheNumber()
    {
        var s = await DraftAsync();
        var key = await s.UploadOpeningPhotoAsync("OPENING_ELECTRICITY");
        await factory.WithDbAsync(db => RoomLedger.Infrastructure.Meters.OpeningAiStore.SaveAsync(db, s.TenancyId,
            new RoomLedger.Infrastructure.Meters.OpeningAiResult(key, false, null, null, null, "Throttled"), default));

        var r = await (await s.LandlordClient.PostJsonAsync(Url(s.TenancyId, "/ai-read"), new { kind = "ELECTRICITY" })).DataAsync();

        Assert.False(r.GetProperty("pending").GetBoolean());
        Assert.False(r.GetProperty("readable").GetBoolean());
        Assert.Contains("nhập số tay", r.GetProperty("note").GetString());
    }

    [Fact]
    public async Task Set_AgainWithoutNewPhotos_KeepsPhotos_AndNewPhotoReplacesOld()
    {
        var s = await DraftAsync();
        await s.SetOpeningAsync(100, 10);
        var first = await OpeningOfAsync(s, s.LandlordClient);
        var firstUrl = first.GetProperty("electricityPhotoUrl").GetString();

        var again = await s.LandlordClient.PutJsonAsync(Url(s.TenancyId), new { electricity = 150, water = 12 });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var kept = await again.DataAsync();
        Assert.Equal(150, kept.GetProperty("electricity").GetInt64());
        Assert.Equal(firstUrl, kept.GetProperty("electricityPhotoUrl").GetString());

        await s.UploadOpeningPhotoAsync("OPENING_ELECTRICITY");
        var replaced = await (await s.LandlordClient.PutJsonAsync(Url(s.TenancyId), new { electricity = 150, water = 12 })).DataAsync();
        Assert.NotEqual(firstUrl, replaced.GetProperty("electricityPhotoUrl").GetString());
        var derived = factory.ObjectStore.Objects.Keys.Count(k => k.Bucket == StorageBucket.Derived && k.Key.StartsWith($"qr/opening/{s.Landlord.Id}/{s.TenancyId}/"));
        Assert.Equal(2, derived);   // ảnh điện cũ đã bị xóa
    }

    [Fact]
    public async Task Upload_OnlyLandlordOfTheTenancy()
    {
        var s = await DraftAsync();
        var body = new { targetType = "OPENING_WATER", targetId = s.TenancyId, fileName = "n.jpg", contentType = "image/jpeg", size = 1500, sha256 = Scenario.Sha };

        var ok = await s.LandlordClient.PostJsonAsync("/api/v1/uploads", body);
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        Assert.EndsWith(".jpg", (await ok.DataAsync()).GetProperty("uploadUrl").GetString());

        var stranger = factory.ClientFor(TestUser.Landlord($"other-{Guid.NewGuid():N}@example.com"));
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostJsonAsync("/api/v1/uploads", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await s.TenantClient.PostJsonAsync("/api/v1/uploads", body)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await s.LandlordClient.PostJsonAsync("/api/v1/uploads", new { targetType = "OPENING_WATER", targetId = s.TenancyId, fileName = "n.pdf", contentType = "application/pdf", size = 1500, sha256 = Scenario.Sha })).StatusCode);
    }

    [Fact]
    public async Task Set_ByStrangerOrTenant_IsRejected()
    {
        var s = await DraftAsync();
        await s.UploadOpeningPhotoAsync("OPENING_ELECTRICITY");
        await s.UploadOpeningPhotoAsync("OPENING_WATER");
        var stranger = factory.ClientFor(TestUser.Landlord($"other-{Guid.NewGuid():N}@example.com"));

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PutJsonAsync(Url(s.TenancyId), new { electricity = 1, water = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await s.TenantClient.PutJsonAsync(Url(s.TenancyId), new { electricity = 1, water = 1 })).StatusCode);
    }

    [Fact]
    public async Task Tenant_SeesOpening_AndConfirms_ThenLandlordCannotChangeIt()
    {
        var s = await ActiveAsync();
        var seen = await OpeningOfAsync(s, s.TenantClient);
        Assert.Equal("PENDING_CONFIRM", seen.GetProperty("status").GetString());
        Assert.Equal("2026-11", seen.GetProperty("period").GetString());
        Assert.Equal(120, seen.GetProperty("electricity").GetInt64());
        Assert.Equal(15, seen.GetProperty("water").GetInt64());
        Assert.NotEqual(JsonValueKind.Null, seen.GetProperty("waterPhotoUrl").ValueKind);

        var res = await s.TenantClient.PostJsonAsync(Url(s.TenancyId, "/respond"), new { decision = "CONFIRM" });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var opening = await res.DataAsync();
        Assert.Equal("CONFIRMED", opening.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, opening.GetProperty("respondedAt").ValueKind);
        Assert.Equal(1, await factory.WithDbAsync(db =>
            db.AuditEvents.CountAsync(a => a.TargetId == s.TenancyId && a.EventType == "OPENING_READINGS_CONFIRMED")));

        await AssertError(await s.LandlordClient.PutJsonAsync(Url(s.TenancyId), new { electricity = 200, water = 20 }),
            HttpStatusCode.Conflict, "INVALID_STATE");
        await AssertError(await s.LandlordClient.PostJsonAsync("/api/v1/uploads",
            new { targetType = "OPENING_WATER", targetId = s.TenancyId, fileName = "n.jpg", contentType = "image/jpeg", size = 1500, sha256 = Scenario.Sha }),
            HttpStatusCode.Conflict, "INVALID_STATE");
        // Trả lời lần hai: không còn chờ xác nhận
        await AssertError(await s.TenantClient.PostJsonAsync(Url(s.TenancyId, "/respond"), new { decision = "CONFIRM" }),
            HttpStatusCode.Conflict, "INVALID_STATE");
    }

    [Fact]
    public async Task Tenant_Disputes_RequiresKindAndReason_ThenLandlordFixesAndResubmits()
    {
        var s = await ActiveAsync();
        var respond = Url(s.TenancyId, "/respond");

        await AssertError(await s.TenantClient.PostJsonAsync(respond, new { decision = "REJECT", reason = "Số điện không đúng" }), HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        await AssertError(await s.TenantClient.PostJsonAsync(respond, new { decision = "REJECT", kind = "ELECTRICITY" }), HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        await AssertError(await s.TenantClient.PostJsonAsync(respond, new { decision = "REJECT", kind = "ELECTRICITY", reason = "ab" }), HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        await AssertError(await s.TenantClient.PostJsonAsync(respond, new { }), HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        Assert.Equal("PENDING_CONFIRM", (await OpeningOfAsync(s, s.TenantClient)).GetProperty("status").GetString());

        var res = await s.TenantClient.PostJsonAsync(respond, new { decision = "REJECT", kind = "ELECTRICITY", reason = "  Đồng hồ điện thực tế là 130  " });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var landlordView = await OpeningOfAsync(s, s.LandlordClient);
        Assert.Equal("DISPUTED", landlordView.GetProperty("status").GetString());
        Assert.Equal("ELECTRICITY", landlordView.GetProperty("disputeKind").GetString());
        Assert.Equal("Đồng hồ điện thực tế là 130", landlordView.GetProperty("disputeReason").GetString());
        Assert.Equal("OpeningReadingsDisputed", factory.Events.Published.Last().DetailType);
        await AssertError(await s.TenantClient.PostJsonAsync(respond, new { decision = "CONFIRM" }), HttpStatusCode.Conflict, "INVALID_STATE");

        // Chủ nhà sửa lại: khiếu nại được xóa, chờ người thuê xác nhận lại
        var fixedUp = await (await s.LandlordClient.PutJsonAsync(Url(s.TenancyId), new { electricity = 130, water = 15 })).DataAsync();
        Assert.Equal("PENDING_CONFIRM", fixedUp.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, fixedUp.GetProperty("disputeKind").ValueKind);
        Assert.Equal(JsonValueKind.Null, fixedUp.GetProperty("disputeReason").ValueKind);
        Assert.Equal(JsonValueKind.Null, fixedUp.GetProperty("respondedAt").ValueKind);
        Assert.Equal("CONFIRMED", (await (await s.TenantClient.PostJsonAsync(respond, new { decision = "CONFIRM" })).DataAsync()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Respond_OnlyByTheTenantOfTheTenancy()
    {
        var s = await ActiveAsync();
        var body = new { decision = "CONFIRM" };
        var otherTenant = factory.ClientFor(TestUser.Tenant($"other-{Guid.NewGuid():N}@example.com"));

        Assert.Equal(HttpStatusCode.Forbidden, (await s.LandlordClient.PostJsonAsync(Url(s.TenancyId, "/respond"), body)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherTenant.PostJsonAsync(Url(s.TenancyId, "/respond"), body)).StatusCode);
        Assert.Equal("PENDING_CONFIRM", (await OpeningOfAsync(s, s.LandlordClient)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Set_AfterConfirmedMonthlyReading_Gets409()
    {
        var s = await ActiveAsync();
        await s.ConfirmedReadingAsync("2026-12", MeterKind.Electricity, 500);

        await AssertError(await s.LandlordClient.PutJsonAsync(Url(s.TenancyId), new { electricity = 1, water = 1 }),
            HttpStatusCode.Conflict, "INVALID_STATE");
    }

    [Fact]
    public async Task GetTenancy_WithoutOpening_ReturnsEmptyOpening()
    {
        var s = await DraftAsync();

        var opening = await OpeningOfAsync(s, s.LandlordClient);

        Assert.Equal("2026-08", opening.GetProperty("period").GetString());
        Assert.Equal(JsonValueKind.Null, opening.GetProperty("status").ValueKind);
        Assert.Equal(JsonValueKind.Null, opening.GetProperty("electricity").ValueKind);
        Assert.Equal(JsonValueKind.Null, opening.GetProperty("electricityPhotoUrl").ValueKind);
    }

    private Task<HttpResponseMessage> CreateReadingAsync(Scenario s, string period) =>
        s.LandlordClient.PostJsonAsync($"/api/v1/rooms/{s.RoomId}/meter-readings",
            new { kind = "ELECTRICITY", period, fileName = "dong-ho.jpg", contentType = "image/jpeg", size = 1000, sha256 = Scenario.Sha });

    [Fact]
    public async Task MeterReading_StartMonthAndEarlier_AreRejected_NextMonthAllowed_WithOpeningAsPrevious()
    {
        var s = await ActiveAsync("2026-10-10");

        var start = await CreateReadingAsync(s, "2026-10");
        var body = await AssertError(start, HttpStatusCode.Conflict, "INVALID_STATE");
        Assert.Contains("10/2026", body.GetProperty("message").GetString());
        await AssertError(await CreateReadingAsync(s, "2026-09"), HttpStatusCode.Conflict, "INVALID_STATE");

        var next = await CreateReadingAsync(s, "2026-11");
        Assert.Equal(HttpStatusCode.Created, next.StatusCode);
        Assert.Equal(120, (await next.DataAsync()).GetProperty("reading").GetProperty("previousValue").GetInt64());
        Assert.Equal(0, await factory.WithDbAsync(db => db.MeterReadings.CountAsync(m => m.TenancyId == s.TenancyId && string.Compare(m.Period, "2026-11") < 0)));
    }

    [Fact]
    public async Task MeterReadingList_OmitsRoomsStillInTheirStartMonth()
    {
        var s = await ActiveAsync("2026-10-10");
        var list = $"/api/v1/properties/{s.PropertyId}/meter-readings?period=";

        Assert.Empty((await (await s.LandlordClient.GetAsync(list + "2026-10")).DataAsync()).EnumerateArray());
        Assert.Empty((await (await s.LandlordClient.GetAsync(list + "2026-09")).DataAsync()).EnumerateArray());
        var november = await (await s.LandlordClient.GetAsync(list + "2026-11")).DataAsync();
        Assert.Single(november.EnumerateArray());
        Assert.Equal(s.RoomId, november[0].GetProperty("roomId").GetGuid());
    }
}
