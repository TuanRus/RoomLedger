using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RoomLedger.Api.Contracts;
using RoomLedger.Core.Abstractions;
using RoomLedger.Core.Common;
using RoomLedger.Core.Domain;
using RoomLedger.Core.Domain.Enums;
using RoomLedger.Infrastructure.Meters;
using RoomLedger.Infrastructure.Persistence;

namespace RoomLedger.Api.Services;

/**
 * Chỉ số điện nước ban đầu ghi trong hợp đồng, kèm ảnh đồng hồ. Thuộc tháng bắt đầu thuê (ngày bắt đầu hợp đồng):
 * tháng đó là mốc, ghi chỉ số hằng tháng chỉ tính từ tháng sau.
 * Luồng: POST /uploads (OPENING_ELECTRICITY, OPENING_WATER, targetId là tenancyId) → PUT lên incoming →
 * PUT /tenancies/{id}/opening-readings (kiểm object có thật, chép sang derived vì incoming tự xóa sau 7 ngày, lưu số) →
 * người thuê chấp nhận hoặc khiếu nại một đồng hồ qua POST /tenancies/{id}/opening-readings/respond.
 * Khóa derived nằm dưới tiền tố qr/ (opening/...) để dùng đúng quyền ghi/xóa S3 đã cấp cho API, không đổi IAM (giống ảnh chuyển khoản).
 *
 * @author Tuấn
 * @version 1.0
 */
public class OpeningReadingAppService(
    AppDbContext db, ICurrentUser user, IStorage storage, IObjectStore objects, IEventPublisher events)
{
    /** Ảnh đồng hồ hiện trong chi tiết hợp đồng, FE giữ trong bộ nhớ nên link phải còn dùng được lâu (như ảnh chuyển khoản). */
    public static readonly TimeSpan PhotoLifetime = TimeSpan.FromHours(1);

    /**
     * POST /uploads với OPENING_ELECTRICITY hoặc OPENING_WATER (targetId là tenancyId): chỉ chủ nhà của hợp đồng,
     * hợp đồng chưa quyết toán và chỉ số chưa được người thuê chấp nhận. Lưu key chờ, trả presigned PUT;
     * ảnh đang dùng chưa bị đụng tới cho đến khi chủ nhà lưu chỉ số.
     *
     * @author Tuấn
     * @version 1.0
     */
    public async Task<UploadUrlResponse> CreateUploadAsync(CreateUploadRequest req, MeterKind kind, CancellationToken ct)
    {
        if (user.Role != UserRole.Landlord)
        {
            throw new ForbiddenException("Chỉ chủ nhà tải được ảnh chỉ số ban đầu");
        }

        var ext = UploadAppService.CheckFile(req, UploadAppService.PhotoRules);
        var landlordId = user.UserId;
        var tenancy = await db.Tenancies.FirstOrDefaultAsync(t => t.Id == req.TargetId && t.LandlordId == landlordId, ct)
            ?? throw new NotFoundException("Không tìm thấy hợp đồng");
        EnsureEditable(tenancy);

        var key = UploadAppService.Key(tenancy.LandlordId, tenancy.Id, tenancy.Id, UuidV7.NewGuid(), ext);
        var previous = kind == MeterKind.Electricity ? tenancy.OpeningElectricityPendingKey : tenancy.OpeningWaterPendingKey;
        if (kind == MeterKind.Electricity)
        {
            tenancy.OpeningElectricityPendingKey = key;
            tenancy.OpeningElectricityAi = null;
        }
        else
        {
            tenancy.OpeningWaterPendingKey = key;
            tenancy.OpeningWaterAi = null;
        }

        db.Audit(AuditEventTypes.UploadRequested, nameof(Tenancy), tenancy.Id);
        await db.SaveChangesAsync(ct);
        if (previous is not null)
        {
            await TryDeleteAsync(StorageBucket.Incoming, previous, ct);
        }

        var url = storage.CreateUploadUrl(key, req.ContentType!.ToLowerInvariant(), req.Sha256!, UploadAppService.UploadLifetime);
        return new UploadUrlResponse(Guid.Parse(Path.GetFileNameWithoutExtension(key)), url.Url, url.Method, url.Headers, url.ExpiresAt);
    }

    /**
     * POST /tenancies/{id}/opening-readings/ai-read: kết quả AI đọc ảnh đồng hồ vừa tải lên (key chờ, chưa lưu) để FE
     * điền sẵn số. Không đổi chỉ số đã lưu; chủ nhà vẫn xem lại, sửa và bấm lưu. Đang đọc thì pending=true; AI đọc lỗi
     * thì readable=false để nhập tay.
     *
     * @author Tuấn
     * @version 1.0
     */
    public async Task<OpeningPhotoReadResponse> ReadPhotoAsync(Guid tenancyId, ReadOpeningPhotoRequest req, CancellationToken ct)
    {
        new Validator().Require(req.Kind is not null, "kind", "Chọn đồng hồ điện hoặc nước").ThrowIfInvalid();
        var kind = req.Kind!.Value;
        var landlordId = user.UserId;
        var tenancy = await db.Tenancies.FirstOrDefaultAsync(t => t.Id == tenancyId && t.LandlordId == landlordId, ct)
            ?? throw new NotFoundException("Không tìm thấy hợp đồng");
        EnsureEditable(tenancy);

        var key = kind == MeterKind.Electricity ? tenancy.OpeningElectricityPendingKey : tenancy.OpeningWaterPendingKey;
        if (key is null || await objects.GetSizeAsync(StorageBucket.Incoming, key, ct) is null)
        {
            throw new InvalidStateException("Chưa có ảnh mới tải lên để AI đọc");
        }

        // Ảnh vừa tải lên đi qua state machine đọc đồng hồ (S3 → EventBridge → Step Functions → read-document gọi
        // Bedrock → meter-persist ghi kết quả vào hợp đồng); chưa có kết quả thì FE hỏi lại sau vài giây.
        var result = OpeningAiStore.ResultFor(tenancy, kind);
        if (result is null)
        {
            return new OpeningPhotoReadResponse(true, false, null, null, null, Pending: true);
        }

        return result.Readable && result.Value is not null
            ? new OpeningPhotoReadResponse(true, true, result.Value, result.Confidence, result.Note)
            : new OpeningPhotoReadResponse(true, false, null, null, "AI không đọc được ảnh, nhập số tay");
    }

    /**
     * PUT /tenancies/{id}/opening-readings: chủ nhà lưu chỉ số điện, nước ban đầu. Cả hai số không âm và cả hai ảnh
     * (mới tải lên hoặc đã lưu từ lần trước). Từ chối khi người thuê đã chấp nhận, hợp đồng đã quyết toán hoặc đã có
     * chỉ số tháng được xác nhận. Ảnh mới được chép từ incoming sang derived; trạng thái về PENDING_CONFIRM và xóa khiếu nại cũ.
     *
     * @author Tuấn
     * @version 1.0
     */
    public async Task<OpeningReadingsResponse> SetAsync(Guid tenancyId, SetOpeningReadingsRequest req, CancellationToken ct)
    {
        var v = new Validator()
            .Require(req.Electricity is >= 0, "electricity", "Chỉ số điện phải từ 0 trở lên")
            .Require(req.Water is >= 0, "water", "Chỉ số nước phải từ 0 trở lên");
        v.ThrowIfInvalid();

        var landlordId = user.UserId;
        var replaced = new List<(StorageBucket Bucket, string Key)>();
        Tenancy tenancy;
        string? period;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            tenancy = await LockAsync(db.Tenancies.Where(t => t.Id == tenancyId && t.LandlordId == landlordId), ct);
            EnsureEditable(tenancy);
            if (await db.MeterReadings.AnyAsync(m => m.TenancyId == tenancy.Id && m.Status == MeterReadingStatus.Confirmed, ct))
            {
                throw new InvalidStateException("Hợp đồng đã có chỉ số tháng được xác nhận, không sửa chỉ số ban đầu được");
            }

            var electricityKey = await PromotePhotoAsync(tenancy, MeterKind.Electricity, replaced, ct);
            var waterKey = await PromotePhotoAsync(tenancy, MeterKind.Water, replaced, ct);
            var oldElectricity = tenancy.OpeningElectricity;
            var oldWater = tenancy.OpeningWater;
            tenancy.OpeningElectricity = req.Electricity;
            tenancy.OpeningWater = req.Water;
            tenancy.OpeningElectricityPhotoKey = electricityKey;
            tenancy.OpeningWaterPhotoKey = waterKey;
            tenancy.OpeningStatus = OpeningReadingsStatus.PendingConfirm;
            tenancy.OpeningDisputeKind = null;
            tenancy.OpeningDisputeReason = null;
            tenancy.OpeningRespondedAt = null;
            db.Audit(AuditEventTypes.OpeningReadingsSet, nameof(Tenancy), tenancy.Id, JsonSerializer.Serialize(new
            {
                electricity = req.Electricity,
                water = req.Water,
                oldElectricity,
                oldWater,
            }));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            period = await StartPeriodAsync(tenancy.Id, ct);
        }

        foreach (var (bucket, key) in replaced)
        {
            await TryDeleteAsync(bucket, key, ct);
        }

        return ToResponse(tenancy, period);
    }

    /**
     * POST /tenancies/{id}/opening-readings/respond: người thuê của hợp đồng chấp nhận hoặc khiếu nại một trong hai chỉ số.
     * Chỉ khi đang PENDING_CONFIRM. REJECT cần kind (điện hoặc nước) và lý do 3 đến 1000 ký tự; chủ nhà sửa lại và lưu thì quay về PENDING_CONFIRM.
     *
     * @author Tuấn
     * @version 1.0
     */
    public async Task<OpeningReadingsResponse> RespondAsync(Guid tenancyId, RespondOpeningReadingsRequest req, CancellationToken ct)
    {
        var decision = req.Decision ?? throw ValidationException.For("decision", "Hãy chọn chấp nhận hoặc khiếu nại");
        var reason = req.Reason?.Trim();
        if (decision == ConfirmDecision.Reject)
        {
            new Validator()
                .Require(req.Kind is not null, "kind", "Hãy chọn đồng hồ điện hoặc nước cần khiếu nại")
                .Text(reason, "reason", 3, 1000, "Lý do")
                .ThrowIfInvalid();
        }

        var tenantId = user.UserId;
        Tenancy tenancy;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            tenancy = await LockAsync(db.Tenancies.Where(t => t.Id == tenancyId && t.TenantId == tenantId), ct);
            if (tenancy.OpeningStatus != OpeningReadingsStatus.PendingConfirm)
            {
                throw new InvalidStateException("Chỉ số ban đầu không ở trạng thái chờ xác nhận");
            }

            tenancy.OpeningRespondedAt = db.Now;
            if (decision == ConfirmDecision.Confirm)
            {
                tenancy.OpeningStatus = OpeningReadingsStatus.Confirmed;
                db.Audit(AuditEventTypes.OpeningReadingsConfirmed, nameof(Tenancy), tenancy.Id);
            }
            else
            {
                tenancy.OpeningStatus = OpeningReadingsStatus.Disputed;
                tenancy.OpeningDisputeKind = req.Kind;
                tenancy.OpeningDisputeReason = reason;
                db.Audit(AuditEventTypes.OpeningReadingsDisputed, nameof(Tenancy), tenancy.Id,
                    JsonSerializer.Serialize(new { kind = req.Kind }));
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        if (decision == ConfirmDecision.Reject)
        {
            await events.PublishAsync("OpeningReadingsDisputed", new { tenancyId = tenancy.Id, kind = req.Kind }, ct);
        }

        return ToResponse(tenancy, await StartPeriodAsync(tenancy.Id, ct));
    }

    /**
     * Chỉ số ban đầu cho chi tiết hợp đồng; period là tháng của ngày bắt đầu (phiên bản mới nhất có ngày bắt đầu).
     *
     * @author Tuấn
     * @version 1.0
     */
    public OpeningReadingsResponse ToResponse(Tenancy t, string? period) => new(
        period, t.OpeningElectricity, t.OpeningWater, PhotoUrl(t.OpeningElectricityPhotoKey), PhotoUrl(t.OpeningWaterPhotoKey),
        t.OpeningStatus, t.OpeningDisputeKind, t.OpeningDisputeReason, t.OpeningRespondedAt);

    /**
     * Đã nhập đủ chỉ số và ảnh hai đồng hồ (điều kiện để mời người thuê).
     *
     * @author Tuấn
     * @version 1.0
     */
    public static bool IsComplete(Tenancy t) =>
        t.OpeningStatus is not null && t.OpeningElectricity is not null && t.OpeningWater is not null
        && t.OpeningElectricityPhotoKey is not null && t.OpeningWaterPhotoKey is not null;

    private static void EnsureEditable(Tenancy tenancy)
    {
        if (tenancy.Status == TenancyStatus.Settled)
        {
            throw new InvalidStateException("Hợp đồng đã quyết toán, không sửa chỉ số ban đầu được");
        }

        if (tenancy.OpeningStatus == OpeningReadingsStatus.Confirmed)
        {
            throw new InvalidStateException("Người thuê đã chấp nhận chỉ số ban đầu, không sửa được nữa");
        }
    }

    /**
     * Khóa dòng tenancy bằng UPDATE có điều kiện trong transaction đang mở (đụng updated_at), rồi đọc lại để theo dõi thay đổi.
     * Không có dòng (sai chủ hoặc người thuê) thì 404.
     */
    private async Task<Tenancy> LockAsync(IQueryable<Tenancy> scope, CancellationToken ct)
    {
        var now = db.Now;
        var id = await scope.Select(t => t.Id).FirstOrDefaultAsync(ct);
        if (id == Guid.Empty || await db.Tenancies.Where(t => t.Id == id).ExecuteUpdateAsync(s => s.SetProperty(t => t.UpdatedAt, now), ct) == 0)
        {
            throw new NotFoundException("Không tìm thấy hợp đồng");
        }

        return await db.Tenancies.AsTracking().FirstAsync(t => t.Id == id, ct);
    }

    /**
     * Ảnh của một đồng hồ sau khi lưu: có file mới chờ thì kiểm object và chép sang derived (đổi ảnh đang dùng);
     * không thì giữ ảnh đã lưu. Không có ảnh nào → 409. Ghi vào replaced các object cũ cần xóa sau khi commit.
     */
    private async Task<string> PromotePhotoAsync(Tenancy t, MeterKind kind, List<(StorageBucket Bucket, string Key)> replaced, CancellationToken ct)
    {
        var electricity = kind == MeterKind.Electricity;
        var label = electricity ? "điện" : "nước";
        var pending = electricity ? t.OpeningElectricityPendingKey : t.OpeningWaterPendingKey;
        var live = electricity ? t.OpeningElectricityPhotoKey : t.OpeningWaterPhotoKey;
        string? promoted = null;
        if (pending is not null)
        {
            var size = await objects.GetSizeAsync(StorageBucket.Incoming, pending, ct);
            if (size is not null)
            {
                promoted = $"qr/opening/{t.LandlordId}/{t.Id}/{Path.GetFileName(pending)}";
                try
                {
                    await objects.CopyAsync(StorageBucket.Incoming, pending, StorageBucket.Derived, promoted, ct);
                }
                catch (FileNotFoundException)
                {
                    promoted = null;   // object biến mất giữa lúc kiểm và lúc chép: coi như chưa tải
                }
            }
        }

        if (promoted is null && live is null)
        {
            throw new InvalidStateException($"Hãy tải ảnh đồng hồ {label} lên trước khi lưu chỉ số ban đầu");
        }

        if (pending is not null)
        {
            replaced.Add((StorageBucket.Incoming, pending));
        }

        if (promoted is not null && live is not null)
        {
            replaced.Add((StorageBucket.Derived, live));
        }

        if (electricity)
        {
            t.OpeningElectricityPendingKey = null;
            t.OpeningElectricityAi = null;
        }
        else
        {
            t.OpeningWaterPendingKey = null;
            t.OpeningWaterAi = null;
        }

        return promoted ?? live!;
    }

    private async Task<string?> StartPeriodAsync(Guid tenancyId, CancellationToken ct) =>
        Period.Of(await db.TenancyVersions.AsNoTracking()
            .Where(v => v.TenancyId == tenancyId && v.StartDate != null)
            .OrderByDescending(v => v.Number)
            .Select(v => v.StartDate)
            .FirstOrDefaultAsync(ct));

    private string? PhotoUrl(string? key) =>
        key is null ? null : storage.CreateDownloadUrl(StorageBucket.Derived, key, PhotoLifetime);

    private async Task TryDeleteAsync(StorageBucket bucket, string key, CancellationToken ct)
    {
        try
        {
            await objects.DeleteAsync(bucket, key, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Object mồ côi tự dọn bằng lifecycle (incoming) hoặc xóa tay; không để lỗi S3 chặn thao tác
        }
    }
}
