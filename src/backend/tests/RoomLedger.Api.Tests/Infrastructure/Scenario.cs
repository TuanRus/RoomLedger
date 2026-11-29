using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RoomLedger.Core.Abstractions;
using RoomLedger.Core.Domain;
using RoomLedger.Core.Domain.Enums;

namespace RoomLedger.Api.Tests.Infrastructure;

/**
 * Dựng nhanh dữ liệu qua API thật: nhà trọ, phòng, hợp đồng đã khóa có người thuê.
 *
 * @author Tuấn
 * @version 1.0
 */
public class Scenario(ApiFactory factory)
{
    public const string Sha = "n4bQgYhMfWWaL+qgxVrQFaO/TxsrC4Is0V1sFbDwCgg=";

    public TestUser Landlord { get; } = TestUser.Landlord($"landlord-{Guid.NewGuid():N}@example.com");
    public TestUser Tenant { get; } = TestUser.Tenant($"tenant-{Guid.NewGuid():N}@example.com");
    public HttpClient LandlordClient => _landlord ??= factory.ClientFor(Landlord);
    public HttpClient TenantClient => _tenant ??= factory.ClientFor(Tenant);
    public Guid PropertyId { get; private set; }
    public Guid RoomId { get; private set; }
    public Guid TenancyId { get; set; }
    private Guid _openingFor;
    public bool OpeningSet => _openingFor == TenancyId && TenancyId != Guid.Empty;

    private HttpClient? _landlord;
    private HttpClient? _tenant;

    /**
     * Tạo nhà trọ và một phòng.
     *
     * @author Tuấn
     * @version 1.0
     */
    public async Task<Scenario> WithRoomAsync(string code = "P.204")
    {
        var p = await LandlordClient.PostJsonAsync("/api/v1/properties",
            new { name = "Nhà trọ Hoa Sen", address = "12 Lê Lợi, Q1", electricityRate = 3500, waterRate = 20000, serviceFee = 100000 });
        Assert.Equal(HttpStatusCode.Created, p.StatusCode);
        PropertyId = (await p.DataAsync()).GetProperty("propertyId").GetGuid();
        var r = await LandlordClient.PostJsonAsync($"/api/v1/properties/{PropertyId}/rooms",
            new { code, monthlyRent = 3500000, areas = new[] { new { name = "Phòng ngủ", minPhotos = 4 } } });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        RoomId = (await r.DataAsync()).GetProperty("roomId").GetGuid();
        return this;
    }

    /**
     * Tạo hợp đồng, lưu điều khoản, mời, người thuê nhận lời mời và xác nhận → hợp đồng ACTIVE, phiên bản v1 LOCKED.
     *
     * @author Tuấn
     * @version 1.0
     */
    public async Task<Scenario> WithActiveTenancyAsync()
    {
        await WithRoomAsync();
        var t = await LandlordClient.PostAsync($"/api/v1/rooms/{RoomId}/tenancies", null);
        TenancyId = (await t.DataAsync()).GetProperty("tenancyId").GetGuid();
        var terms = await LandlordClient.PatchJsonAsync($"/api/v1/tenancies/{TenancyId}/versions/1/terms", ValidTerms);
        Assert.Equal(HttpStatusCode.OK, terms.StatusCode);
        var token = await InviteAsync(Tenant.Email);
        var accept = await TenantClient.PostAsync($"/api/v1/invites/{token}/accept", null);
        Assert.Equal(HttpStatusCode.OK, accept.StatusCode);
        var confirm = await TenantClient.PostJsonAsync($"/api/v1/tenancies/{TenancyId}/versions/1/confirm", new { decision = "CONFIRM" });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        return this;
    }

    /**
     * Chủ nhà nhập chỉ số điện nước ban đầu kèm hai ảnh (xin link, đặt file lên "S3" giả, lưu) cho hợp đồng hiện tại.
     * Bắt buộc trước khi mời người thuê.
     *
     * @author Tuấn
     * @version 1.0
     */
    public async Task SetOpeningAsync(long electricity = 120, long water = 15)
    {
        await UploadOpeningPhotoAsync("OPENING_ELECTRICITY");
        await UploadOpeningPhotoAsync("OPENING_WATER");
        var res = await LandlordClient.PutJsonAsync($"/api/v1/tenancies/{TenancyId}/opening-readings", new { electricity, water });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        _openingFor = TenancyId;
    }

    /**
     * Xóa chỉ số điện nước ban đầu của hợp đồng (ghi thẳng vào database) cho test biên bản nhận phòng cần trạng thái "chưa có chỉ số".
     *
     * @author Tuấn
     * @version 1.0
     */
    public Task<int> ClearOpeningAsync() => factory.WithDbAsync(db => db.Tenancies.IgnoreQueryFilters()
        .Where(t => t.Id == TenancyId)
        .ExecuteUpdateAsync(x => x
            .SetProperty(t => t.OpeningElectricity, (long?)null)
            .SetProperty(t => t.OpeningWater, (long?)null)
            .SetProperty(t => t.OpeningElectricityPhotoKey, (string?)null)
            .SetProperty(t => t.OpeningWaterPhotoKey, (string?)null)
            .SetProperty(t => t.OpeningStatus, (OpeningReadingsStatus?)null)));

    /** Xin link tải ảnh đồng hồ ban đầu rồi đặt file lên bucket incoming giả như trình duyệt PUT; trả key incoming. */
    public async Task<string> UploadOpeningPhotoAsync(string targetType, bool put = true)
    {
        var res = await LandlordClient.PostJsonAsync("/api/v1/uploads", new
        {
            targetType, targetId = TenancyId, fileName = "dong-ho.jpg", contentType = "image/jpeg", size = 1500, sha256 = Sha,
        });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var key = new Uri((await res.DataAsync()).GetProperty("uploadUrl").GetString()!).AbsolutePath.TrimStart('/');
        if (put)
        {
            factory.ObjectStore.Objects[(StorageBucket.Incoming, key)] = new byte[1500];
        }

        return key;
    }

    /**
     * Gửi lời mời và lấy token gốc từ sự kiện InviteCreated (thay cho email).
     *
     * @author Tuấn
     * @version 1.0
     */
    public async Task<string> InviteAsync(string email)
    {
        if (!OpeningSet)
        {
            await SetOpeningAsync();
        }

        var res = await LandlordClient.PostJsonAsync($"/api/v1/tenancies/{TenancyId}/invites", new { email });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return factory.Events.Last("InviteCreated").GetProperty("token").GetString()!;
    }

    /**
     * Ghi chỉ số đã xác nhận trực tiếp vào database (thay cho luồng AI) để test hóa đơn.
     *
     * @author Tuấn
     * @version 1.0
     */
    public async Task<Guid> ConfirmedReadingAsync(string period, MeterKind kind, long value)
    {
        // Ghi thẳng vào database: API không cho ghi chỉ số của tháng bắt đầu thuê và các tháng trước (chỉ số đầu nằm trong hợp đồng),
        // nhưng test hóa đơn cần chỉ số làm mốc ở các kỳ đó.
        var reading = new MeterReading
        {
            RoomId = RoomId, TenancyId = TenancyId, Period = period, Kind = kind, Status = MeterReadingStatus.Confirmed,
            Value = value, ConfirmedAt = factory.Clock.GetUtcNow(),
            PhotoFileName = "dong-ho.jpg", PhotoContentType = "image/jpeg", PhotoSize = 1000, PhotoSha256 = Sha,
            PhotoStatus = FileStatus.Received, PhotoKey = $"{Guid.NewGuid()}/{TenancyId}/{TenancyId}/{Guid.NewGuid()}.jpg",
        };
        await factory.WithDbAsync(async db =>
        {
            db.MeterReadings.Add(reading);
            return await db.SaveChangesAsync();
        });
        return reading.Id;
    }

    public static readonly object ValidTerms = new
    {
        monthlyRent = 3500000,
        deposit = 7000000,
        startDate = "2026-08-01",
        endDate = "2027-10-31",
        electricityRate = 3500,
        waterRate = 20000,
    };
}
