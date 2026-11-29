using Microsoft.EntityFrameworkCore;
using RoomLedger.Api.Contracts;
using RoomLedger.Core.Abstractions;
using RoomLedger.Core.Common;
using RoomLedger.Core.Domain;
using RoomLedger.Core.Domain.Enums;
using RoomLedger.Core.Services;
using RoomLedger.Infrastructure.Persistence;

namespace RoomLedger.Api.Services;

/**
 * Ảnh chuyển khoản người thuê gửi cho một hóa đơn, chỉ để chủ nhà đối chiếu: không đổi trạng thái hóa đơn,
 * chủ nhà vẫn tự bấm POST /invoices/{id}/paid. Mỗi hóa đơn giữ một ảnh hiện hành, tải lại thì thay ảnh cũ.
 * Đi theo mẫu mã QR: POST /uploads (INVOICE_PAYMENT) → PUT lên incoming → POST /invoices/{id}/payment-proof/confirm
 * (kiểm object có thật và ≤ 10 MB, chép sang derived vì incoming tự xóa sau 7 ngày).
 * Khóa derived nằm dưới tiền tố qr/ (invoice-proof/...) để dùng đúng quyền ghi/xóa S3 đã cấp cho API, không đổi IAM.
 *
 * @author Tuấn
 * @version 1.0
 */
public class InvoiceProofAppService(AppDbContext db, ICurrentUser user, IStorage storage, IObjectStore objects)
{
    /** Cùng thời hạn với link QR: chi tiết hóa đơn được FE giữ trong bộ nhớ nên link phải còn dùng được lâu. */
    public static readonly TimeSpan ProofLifetime = TimeSpan.FromHours(1);

    private static readonly Dictionary<string, string> ProofTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/png"] = "png",
        ["image/jpeg"] = "jpg",
        ["image/webp"] = "webp",
    };

    public static readonly FileRules ProofRules = new(ProofTypes, PaymentRules.MaxPaymentProofBytes);

    /**
     * POST /uploads với INVOICE_PAYMENT (targetId là invoiceId): chỉ người thuê của hóa đơn, hóa đơn phải đang SENT,
     * file png/jpeg/webp ≤ 10 MB. Lưu key chờ trong hóa đơn, trả presigned PUT; ảnh đang dùng chưa bị đụng tới.
     *
     * @author Tuấn
     * @version 1.0
     */
    public async Task<UploadUrlResponse> CreateUploadAsync(CreateUploadRequest req, CancellationToken ct)
    {
        var ext = UploadAppService.CheckFile(req, ProofRules);
        var invoice = await GetOwnTenantInvoiceAsync(req.TargetId!.Value, ct);
        EnsureSent(invoice);
        var fileId = UuidV7.NewGuid();
        var key = UploadAppService.Key(invoice.Tenancy!.LandlordId, invoice.TenancyId, invoice.Id, fileId, ext);
        var previous = invoice.PaymentProofPendingKey;
        invoice.PaymentProofPendingKey = key;
        db.Audit(AuditEventTypes.UploadRequested, nameof(Invoice), invoice.Id);
        await db.SaveChangesAsync(ct);
        if (previous is not null)
        {
            await TryDeleteAsync(StorageBucket.Incoming, previous, ct);
        }

        var url = storage.CreateUploadUrl(key, req.ContentType!.ToLowerInvariant(), req.Sha256!, UploadAppService.UploadLifetime);
        return new UploadUrlResponse(fileId, url.Url, url.Method, url.Headers, url.ExpiresAt);
    }

    /**
     * Xác nhận đã tải ảnh chuyển khoản lên: object phải có thật trong incoming và ≤ 10 MB. Chép sang derived (bền),
     * xóa file incoming và ảnh cũ, ghi PaymentProofAt. Chưa có object → 409 PAYMENT_PROOF_NOT_UPLOADED.
     * Gọi lại khi không còn yêu cầu chờ thì trả hóa đơn hiện tại, không lỗi. Hóa đơn không còn SENT → 409 INVALID_STATE.
     *
     * @author Tuấn
     * @version 1.0
     */
    public async Task ConfirmAsync(Guid invoiceId, CancellationToken ct)
    {
        var invoice = await GetOwnTenantInvoiceAsync(invoiceId, ct);
        if (invoice.PaymentProofPendingKey is null && invoice.PaymentProofKey is not null)
        {
            return;   // gọi lại sau khi đã xác nhận (mạng chậm, bấm hai lần): không lỗi
        }

        EnsureSent(invoice);
        var pending = invoice.PaymentProofPendingKey
            ?? throw new InvalidStateException("Chưa có yêu cầu tải ảnh chuyển khoản, hãy xin link tải lên trước");
        var size = await objects.GetSizeAsync(StorageBucket.Incoming, pending, ct)
            ?? throw NotUploaded();
        if (size > PaymentRules.MaxPaymentProofBytes)
        {
            await TryDeleteAsync(StorageBucket.Incoming, pending, ct);
            invoice.PaymentProofPendingKey = null;
            await db.SaveChangesAsync(ct);
            throw new BadRequestException(ErrorCodes.InvalidFile, $"File phải nhỏ hơn {PaymentRules.MaxPaymentProofBytes / 1024 / 1024} MB");
        }

        var previousKey = invoice.PaymentProofKey;
        var liveKey = $"qr/invoice-proof/{invoice.Tenancy!.LandlordId}/{invoice.Id}/{Path.GetFileName(pending)}";
        try
        {
            await objects.CopyAsync(StorageBucket.Incoming, pending, StorageBucket.Derived, liveKey, ct);
        }
        catch (FileNotFoundException)
        {
            // Object biến mất giữa lúc kiểm và lúc chép (lifecycle, xóa tay): giống như chưa tải
            throw NotUploaded();
        }

        invoice.PaymentProofKey = liveKey;
        invoice.PaymentProofPendingKey = null;
        invoice.PaymentProofAt = db.Now;
        db.Audit(AuditEventTypes.InvoicePaymentProofConfirmed, nameof(Invoice), invoice.Id);
        await db.SaveChangesAsync(ct);
        await TryDeleteAsync(StorageBucket.Incoming, pending, ct);
        if (previousKey is not null)
        {
            await TryDeleteAsync(StorageBucket.Derived, previousKey, ct);
        }
    }

    /**
     * Link xem ảnh chuyển khoản (presigned GET 1 giờ); null nếu hóa đơn chưa có ảnh.
     *
     * @author Tuấn
     * @version 1.0
     */
    public string? ProofUrl(Invoice invoice) =>
        invoice.PaymentProofKey is null ? null : storage.CreateDownloadUrl(StorageBucket.Derived, invoice.PaymentProofKey, ProofLifetime);

    private static ConflictException NotUploaded() =>
        new(ErrorCodes.PaymentProofNotUploaded, "Chưa thấy ảnh chuyển khoản trên hệ thống, hãy tải lên lại");

    private static void EnsureSent(Invoice invoice)
    {
        if (invoice.Status != InvoiceStatus.Sent)
        {
            throw new InvalidStateException("Chỉ gửi được ảnh chuyển khoản khi hóa đơn đang chờ thanh toán");
        }
    }

    private async Task<Invoice> GetOwnTenantInvoiceAsync(Guid invoiceId, CancellationToken ct)
    {
        var tenantId = user.UserId;
        return await db.Invoices.Include(i => i.Tenancy)
            .FirstOrDefaultAsync(i => i.Id == invoiceId && i.Tenancy!.TenantId == tenantId && i.Status != InvoiceStatus.Draft, ct)
            ?? throw new NotFoundException("Không tìm thấy hóa đơn");
    }

    private async Task TryDeleteAsync(StorageBucket bucket, string key, CancellationToken ct)
    {
        try
        {
            await objects.DeleteAsync(bucket, key, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Object mồ côi tự dọn bằng lifecycle (incoming) hoặc xóa tay; không để lỗi S3 chặn thao tác của người thuê
        }
    }
}
