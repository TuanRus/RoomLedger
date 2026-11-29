using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RoomLedger.Core.Domain;
using RoomLedger.Core.Domain.Enums;
using RoomLedger.Infrastructure.Persistence;

namespace RoomLedger.Infrastructure.Meters;

/**
 * Kết quả AI đọc ảnh chỉ số ban đầu, lưu dạng JSON ở tenancy.opening_*_ai. Key là ảnh đã đọc: kết quả chỉ dùng được
 * khi key này vẫn là ảnh pending của đồng hồ đó (chủ nhà chọn ảnh khác thì kết quả cũ bị bỏ qua).
 *
 * @author Tuấn
 * @version 1.0
 */
public sealed record OpeningAiResult(string Key, bool Readable, long? Value, decimal? Confidence, string? Note, string? Error);

/**
 * Ảnh chỉ số ban đầu đi cùng state machine đọc đồng hồ với ảnh chỉ số hằng tháng (S3 → EventBridge → Step Functions →
 * read-document → meter-persist), không thêm thành phần mới: meter-prepare nhận ra ảnh là key pending của một hợp đồng,
 * meter-persist ghi kết quả vào tenancy, API trả cho FE khi FE hỏi lại. Context phải là context hệ thống.
 *
 * @author Tuấn
 * @version 1.0
 */
public static class OpeningAiStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /** Hợp đồng có key này là ảnh pending (điện hoặc nước) và chỉ số ban đầu còn sửa được; không có thì null. */
    public static async Task<(Guid TenancyId, MeterKind Kind)?> FindPendingAsync(AppDbContext db, string key, CancellationToken ct)
    {
        var t = await db.Tenancies.AsNoTracking()
            .Where(x => x.OpeningElectricityPendingKey == key || x.OpeningWaterPendingKey == key)
            .Select(x => new { x.Id, x.Status, x.OpeningStatus, x.OpeningElectricityPendingKey })
            .FirstOrDefaultAsync(ct);
        if (t is null || t.Status == TenancyStatus.Settled || t.OpeningStatus == OpeningReadingsStatus.Confirmed)
        {
            return null;
        }

        return (t.Id, t.OpeningElectricityPendingKey == key ? MeterKind.Electricity : MeterKind.Water);
    }

    /**
     * Ghi kết quả cho đúng đồng hồ mà key còn là ảnh pending. Trả false nếu không còn hợp đồng nào chờ ảnh này
     * (chủ nhà đã chọn ảnh khác hoặc đã lưu): kết quả cũ không đè lên ảnh mới.
     */
    public static async Task<bool> SaveAsync(AppDbContext db, Guid tenancyId, OpeningAiResult result, CancellationToken ct)
    {
        var tenancy = await db.Tenancies.AsTracking().FirstOrDefaultAsync(t => t.Id == tenancyId, ct);
        if (tenancy is null)
        {
            return false;
        }

        var json = JsonSerializer.Serialize(result, Json);
        if (tenancy.OpeningElectricityPendingKey == result.Key)
        {
            tenancy.OpeningElectricityAi = json;
        }
        else if (tenancy.OpeningWaterPendingKey == result.Key)
        {
            tenancy.OpeningWaterAi = json;
        }
        else
        {
            return false;
        }

        await db.SaveChangesAsync(ct);
        return true;
    }

    /** Kết quả đã lưu của một đồng hồ nếu nó thuộc đúng ảnh pending hiện tại; chưa có (AI đang đọc) thì null. */
    public static OpeningAiResult? ResultFor(Tenancy tenancy, MeterKind kind)
    {
        var (json, pending) = kind == MeterKind.Electricity
            ? (tenancy.OpeningElectricityAi, tenancy.OpeningElectricityPendingKey)
            : (tenancy.OpeningWaterAi, tenancy.OpeningWaterPendingKey);
        if (json is null || pending is null)
        {
            return null;
        }

        var result = JsonSerializer.Deserialize<OpeningAiResult>(json, Json);
        return result?.Key == pending ? result : null;
    }
}
