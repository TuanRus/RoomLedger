using System.Net;
using System.Text.Json;
using RoomLedger.Api.Tests.Infrastructure;
using RoomLedger.Core.Abstractions;
using RoomLedger.Core.Domain.Enums;

namespace RoomLedger.Api.Tests;

/**
 * Test tích hợp ảnh chuyển khoản của người thuê (INVOICE_PAYMENT): xin link → PUT → confirm → xem trong chi tiết hóa đơn.
 * Ảnh chỉ để chủ nhà đối chiếu: không đổi trạng thái hóa đơn.
 *
 * @author Tuấn
 * @version 1.0
 */
public class InvoicePaymentProofTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static string StripHost(string url) => new Uri(url).AbsolutePath.TrimStart('/');

    private static object Body(Guid invoiceId, string contentType = "image/jpeg", long size = 1500) => new
    {
        targetType = "INVOICE_PAYMENT", targetId = invoiceId, fileName = "ck.jpg", contentType, size, sha256 = Scenario.Sha,
    };

    private static string Confirm(Guid invoiceId) => $"/api/v1/invoices/{invoiceId}/payment-proof/confirm";

    /** Hợp đồng đang hiệu lực với một hóa đơn kỳ 2026-11; gửi rồi thì SENT. */
    private async Task<(Scenario S, Guid InvoiceId)> InvoiceAsync(bool send = true)
    {
        var s = await new Scenario(factory).WithActiveTenancyAsync();
        await s.ConfirmedReadingAsync("2026-10", MeterKind.Electricity, 1000);
        await s.ConfirmedReadingAsync("2026-10", MeterKind.Water, 50);
        await s.ConfirmedReadingAsync("2026-11", MeterKind.Electricity, 1120);
        await s.ConfirmedReadingAsync("2026-11", MeterKind.Water, 56);
        var gen = await (await s.LandlordClient.PostJsonAsync($"/api/v1/properties/{s.PropertyId}/invoices:generate", new { period = "2026-11" })).DataAsync();
        var invoiceId = gen.GetProperty("created")[0].GetProperty("invoiceId").GetGuid();
        if (send)
        {
            Assert.Equal(HttpStatusCode.OK, (await s.LandlordClient.PostAsync($"/api/v1/invoices/{invoiceId}/send", null)).StatusCode);
        }

        return (s, invoiceId);
    }

    /** Xin link rồi đặt file lên "S3" giả như trình duyệt PUT; trả key incoming. */
    private async Task<string> UploadAsync(Scenario s, Guid invoiceId, bool put = true, int bytes = 1500)
    {
        var res = await s.TenantClient.PostJsonAsync("/api/v1/uploads", Body(invoiceId, size: bytes));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var key = StripHost((await res.DataAsync()).GetProperty("uploadUrl").GetString()!);
        if (put)
        {
            factory.ObjectStore.Objects[(StorageBucket.Incoming, key)] = new byte[bytes];
        }

        return key;
    }

    [Fact]
    public async Task Tenant_RequestsAndConfirms_OnSentInvoice_StatusUnchanged()
    {
        var (s, id) = await InvoiceAsync();

        var req = await s.TenantClient.PostJsonAsync("/api/v1/uploads", Body(id));
        Assert.Equal(HttpStatusCode.Created, req.StatusCode);
        var data = await req.DataAsync();
        Assert.EndsWith($"/{id}/{data.GetProperty("fileId").GetGuid()}.jpg", data.GetProperty("uploadUrl").GetString());
        var incomingKey = StripHost(data.GetProperty("uploadUrl").GetString()!);

        // Chưa có ảnh trong chi tiết hóa đơn
        var before = await (await s.TenantClient.GetAsync($"/api/v1/invoices/{id}")).DataAsync();
        Assert.Equal(JsonValueKind.Null, before.GetProperty("paymentProofUrl").ValueKind);
        Assert.Equal(JsonValueKind.Null, before.GetProperty("paymentProofAt").ValueKind);

        factory.ObjectStore.Objects[(StorageBucket.Incoming, incomingKey)] = new byte[1500];
        var confirmed = await s.TenantClient.PostAsync(Confirm(id), null);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var detail = await confirmed.DataAsync();
        Assert.Equal("SENT", detail.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("paidAt").ValueKind);
        var proofUrl = detail.GetProperty("paymentProofUrl").GetString()!;
        Assert.Contains("derived.example/qr/invoice-proof/", proofUrl);
        Assert.NotEqual(JsonValueKind.Null, detail.GetProperty("paymentProofAt").ValueKind);
        Assert.False(factory.ObjectStore.Objects.ContainsKey((StorageBucket.Incoming, incomingKey)));
        Assert.True(factory.ObjectStore.Objects.ContainsKey((StorageBucket.Derived, StripHost(proofUrl))));

        // Chủ nhà thấy cùng ảnh, hóa đơn vẫn SENT và vẫn tự đánh dấu đã thu được
        var landlord = await (await s.LandlordClient.GetAsync($"/api/v1/invoices/{id}")).DataAsync();
        Assert.Equal("SENT", landlord.GetProperty("status").GetString());
        Assert.Equal(proofUrl, landlord.GetProperty("paymentProofUrl").GetString());
        var list = await (await s.LandlordClient.GetAsync("/api/v1/invoices?period=2026-11")).DataAsync();
        Assert.NotEqual(JsonValueKind.Null, list.GetProperty("items")[0].GetProperty("paymentProofAt").ValueKind);
        Assert.Equal(HttpStatusCode.OK, (await s.LandlordClient.PostAsync($"/api/v1/invoices/{id}/paid", null)).StatusCode);
    }

    [Fact]
    public async Task Confirm_Repeated_IsIdempotent()
    {
        var (s, id) = await InvoiceAsync();
        await UploadAsync(s, id);
        var first = await (await s.TenantClient.PostAsync(Confirm(id), null)).DataAsync();
        var again = await s.TenantClient.PostAsync(Confirm(id), null);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var data = await again.DataAsync();
        Assert.Equal(first.GetProperty("paymentProofAt").GetDateTimeOffset(), data.GetProperty("paymentProofAt").GetDateTimeOffset());
        Assert.NotEqual(JsonValueKind.Null, data.GetProperty("paymentProofUrl").ValueKind);
    }

    [Fact]
    public async Task Confirm_WithoutObject_ReturnsConflict_AndWithoutRequest_ReturnsInvalidState()
    {
        var (s, id) = await InvoiceAsync();

        var none = await s.TenantClient.PostAsync(Confirm(id), null);
        Assert.Equal(HttpStatusCode.Conflict, none.StatusCode);
        Assert.Equal("INVALID_STATE", (await none.JsonAsync()).GetProperty("errorCode").GetString());

        await UploadAsync(s, id, put: false);
        var missing = await s.TenantClient.PostAsync(Confirm(id), null);
        Assert.Equal(HttpStatusCode.Conflict, missing.StatusCode);
        Assert.Equal("PAYMENT_PROOF_NOT_UPLOADED", (await missing.JsonAsync()).GetProperty("errorCode").GetString());
        var detail = await (await s.TenantClient.GetAsync($"/api/v1/invoices/{id}")).DataAsync();
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("paymentProofUrl").ValueKind);
    }

    [Fact]
    public async Task Upload_Again_ReplacesThePreviousPhoto()
    {
        var (s, id) = await InvoiceAsync();
        await UploadAsync(s, id);
        var firstUrl = (await (await s.TenantClient.PostAsync(Confirm(id), null)).DataAsync()).GetProperty("paymentProofUrl").GetString()!;

        var secondKey = await UploadAsync(s, id);
        // Ảnh cũ vẫn xem được cho tới khi xác nhận ảnh mới
        var during = await (await s.LandlordClient.GetAsync($"/api/v1/invoices/{id}")).DataAsync();
        Assert.Equal(firstUrl, during.GetProperty("paymentProofUrl").GetString());

        var secondUrl = (await (await s.TenantClient.PostAsync(Confirm(id), null)).DataAsync()).GetProperty("paymentProofUrl").GetString()!;
        Assert.NotEqual(firstUrl, secondUrl);
        Assert.False(factory.ObjectStore.Objects.ContainsKey((StorageBucket.Derived, StripHost(firstUrl))));
        Assert.True(factory.ObjectStore.Objects.ContainsKey((StorageBucket.Derived, StripHost(secondUrl))));
        Assert.False(factory.ObjectStore.Objects.ContainsKey((StorageBucket.Incoming, secondKey)));
    }

    [Fact]
    public async Task Landlord_CannotRequestOrConfirm()
    {
        var (s, id) = await InvoiceAsync();
        var req = await s.LandlordClient.PostJsonAsync("/api/v1/uploads", Body(id));
        Assert.Equal(HttpStatusCode.Forbidden, req.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await s.LandlordClient.PostAsync(Confirm(id), null)).StatusCode);
    }

    [Fact]
    public async Task OtherTenant_GetsNotFound()
    {
        var (s, id) = await InvoiceAsync();
        await UploadAsync(s, id);
        var other = factory.ClientFor(TestUser.Tenant($"other-{Guid.NewGuid():N}@example.com"));
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostJsonAsync("/api/v1/uploads", Body(id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync(Confirm(id), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/v1/invoices/{id}")).StatusCode);
        Assert.Equal(0, (await (await other.GetAsync("/api/v1/invoices")).DataAsync()).GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task OtherLandlord_CannotSeeThePhoto()
    {
        var (s, id) = await InvoiceAsync();
        await UploadAsync(s, id);
        await s.TenantClient.PostAsync(Confirm(id), null);
        var other = factory.ClientFor(TestUser.Landlord($"other-{Guid.NewGuid():N}@example.com"));
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/v1/invoices/{id}")).StatusCode);
        Assert.Equal(0, (await (await other.GetAsync("/api/v1/invoices")).DataAsync()).GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task DraftInvoice_IsNotFoundForTheTenant()
    {
        var (s, id) = await InvoiceAsync(send: false);
        Assert.Equal(HttpStatusCode.NotFound, (await s.TenantClient.PostJsonAsync("/api/v1/uploads", Body(id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.TenantClient.PostAsync(Confirm(id), null)).StatusCode);
    }

    [Fact]
    public async Task PaidInvoice_RejectsRequestAndConfirm_ButKeepsAnExistingPhoto()
    {
        var (s, id) = await InvoiceAsync();
        await UploadAsync(s, id);
        await s.TenantClient.PostAsync(Confirm(id), null);
        var pendingKey = await UploadAsync(s, id);   // yêu cầu thay ảnh đang chờ khi chủ nhà đánh dấu đã thu
        Assert.Equal(HttpStatusCode.OK, (await s.LandlordClient.PostAsync($"/api/v1/invoices/{id}/paid", null)).StatusCode);

        var req = await s.TenantClient.PostJsonAsync("/api/v1/uploads", Body(id));
        Assert.Equal(HttpStatusCode.Conflict, req.StatusCode);
        Assert.Equal("INVALID_STATE", (await req.JsonAsync()).GetProperty("errorCode").GetString());
        var confirm = await s.TenantClient.PostAsync(Confirm(id), null);
        Assert.Equal(HttpStatusCode.Conflict, confirm.StatusCode);
        Assert.True(factory.ObjectStore.Objects.ContainsKey((StorageBucket.Incoming, pendingKey)));

        var detail = await (await s.LandlordClient.GetAsync($"/api/v1/invoices/{id}")).DataAsync();
        Assert.Equal("PAID", detail.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, detail.GetProperty("paymentProofUrl").ValueKind);
    }

    [Fact]
    public async Task DisputedInvoice_RejectsRequest()
    {
        var (s, id) = await InvoiceAsync();
        var detail = await (await s.TenantClient.GetAsync($"/api/v1/invoices/{id}")).DataAsync();
        var readingId = detail.GetProperty("water").GetProperty("readingId").GetGuid();
        Assert.Equal(HttpStatusCode.Created, (await s.TenantClient.PostJsonAsync($"/api/v1/invoices/{id}/disputes",
            new { readingId, reason = "Nước tháng này không thể dùng 6 khối" })).StatusCode);
        var req = await s.TenantClient.PostJsonAsync("/api/v1/uploads", Body(id));
        Assert.Equal(HttpStatusCode.Conflict, req.StatusCode);
        Assert.Equal("INVALID_STATE", (await req.JsonAsync()).GetProperty("errorCode").GetString());
    }

    [Theory]
    [InlineData("application/pdf", 1000)]
    [InlineData("image/gif", 1000)]
    [InlineData("image/heic", 1000)]
    [InlineData("image/jpeg", 10L * 1024 * 1024 + 1)]
    public async Task Upload_InvalidFile_ReturnsInvalidFile(string contentType, long size)
    {
        var (s, id) = await InvoiceAsync();
        var res = await s.TenantClient.PostJsonAsync("/api/v1/uploads", Body(id, contentType, size));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("INVALID_FILE", (await res.JsonAsync()).GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task Upload_WithoutSha256_ReturnsValidationError()
    {
        var (s, id) = await InvoiceAsync();
        var res = await s.TenantClient.PostJsonAsync("/api/v1/uploads", new
        {
            targetType = "INVOICE_PAYMENT", targetId = id, fileName = "ck.jpg", contentType = "image/jpeg", size = 1000,
        });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Confirm_OversizedObject_IsRejectedAndPendingCleared()
    {
        var (s, id) = await InvoiceAsync();
        var key = await UploadAsync(s, id, put: false);
        factory.ObjectStore.Objects[(StorageBucket.Incoming, key)] = new byte[10 * 1024 * 1024 + 1];
        var res = await s.TenantClient.PostAsync(Confirm(id), null);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.False(factory.ObjectStore.Objects.ContainsKey((StorageBucket.Incoming, key)));
    }
}
