using RoomLedger.Core.Domain.Enums;

namespace RoomLedger.Core.Domain;

/**
 * Bảng tenancy: hợp đồng thuê của một phòng. landlord_id chép từ phòng để lọc quyền
 * mà không phải join; tenant_id có sau khi người thuê nhận lời mời.
 * opening_electricity, opening_water: chỉ số đồng hồ lúc nhận phòng (BR-18 RULE 5), nhập trong biên bản
 * nhận phòng; hóa đơn kỳ đầu tiên dùng làm chỉ số cũ.
 * opening_*_photo_key: ảnh đồng hồ chủ nhà chụp lúc nhập chỉ số ban đầu (bucket derived, bền); opening_*_pending_key là file vừa xin
 * link tải lên (bucket incoming, tự xóa sau 7 ngày), chỉ thay photo_key khi chủ nhà lưu chỉ số ban đầu.
 * opening_*_ai: kết quả AI đọc ảnh pending (JSON OpeningAiResult, có key của ảnh), do state machine đọc đồng hồ ghi
 * trên AWS; API trả cho FE điền sẵn số, không thay chỉ số đã lưu.
 * opening_status: trạng thái người thuê xác nhận chỉ số ban đầu (null = chủ nhà chưa nhập); opening_dispute_kind, opening_dispute_reason,
 * opening_responded_at: đồng hồ bị khiếu nại, lý do và lúc người thuê trả lời.
 * end_date, end_kind, move_target_room_id: ngày, hình thức và phòng chuyển đến khi chủ nhà kết thúc hợp đồng;
 * last_rent, ended_at, next_tenancy_id: tiền phòng kỳ cuối, thời điểm chốt và hợp đồng mới khi chuyển phòng (luồng kết thúc hợp đồng).
 *
 * @author Tuấn
 * @version 1.4
 */
public class Tenancy : AuditableEntity
{
    public Guid RoomId { get; set; }
    public Guid LandlordId { get; set; }
    public Guid? TenantId { get; set; }
    public TenancyStatus Status { get; set; } = TenancyStatus.Draft;
    public long? OpeningElectricity { get; set; }
    public long? OpeningWater { get; set; }
    public string? OpeningElectricityPhotoKey { get; set; }
    public string? OpeningElectricityPendingKey { get; set; }
    public string? OpeningWaterPhotoKey { get; set; }
    public string? OpeningWaterPendingKey { get; set; }
    public string? OpeningElectricityAi { get; set; }
    public string? OpeningWaterAi { get; set; }
    public OpeningReadingsStatus? OpeningStatus { get; set; }
    public MeterKind? OpeningDisputeKind { get; set; }
    public string? OpeningDisputeReason { get; set; }
    public DateTimeOffset? OpeningRespondedAt { get; set; }
    public DateOnly? EndDate { get; set; }
    public EndKind? EndKind { get; set; }
    public Guid? MoveTargetRoomId { get; set; }
    public long? LastRent { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    /** Hợp đồng mới ở phòng đích khi kết thúc theo hình thức MOVE. */
    public Guid? NextTenancyId { get; set; }
    public Room? Room { get; set; }
    public List<TenancyVersion> Versions { get; set; } = [];
}
