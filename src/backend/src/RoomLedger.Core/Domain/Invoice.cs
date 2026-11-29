using RoomLedger.Core.Domain.Enums;

namespace RoomLedger.Core.Domain;

/**
 * Bảng invoice: hóa đơn tháng của một hợp đồng. Unique (tenancy_id, period).
 * Mọi số tiền là bigint VND; giữ lại chỉ số và đơn giá đã dùng để tra lại được cách tính.
 * due_date: hạn thanh toán chốt lúc lập hóa đơn (null với hóa đơn cũ), đổi cài đặt nhà trọ sau đó không làm dời hạn.
 * Ảnh chuyển khoản do người thuê gửi để chủ nhà đối chiếu (không đổi trạng thái hóa đơn): PaymentProofKey là file đang dùng
 * (bucket derived, bền); PaymentProofPendingKey là file vừa xin link tải lên (bucket incoming, tự xóa sau 7 ngày),
 * chỉ thay PaymentProofKey khi người thuê xác nhận đã tải xong; PaymentProofAt là lúc xác nhận.
 *
 * @author Tuấn
 * @version 1.3
 */
public class Invoice : AuditableEntity
{
    public Guid TenancyId { get; set; }
    public string Period { get; set; } = "";
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Draft;
    public long RoomRent { get; set; }
    public Guid ElectricityReadingId { get; set; }
    public long ElectricityPrevious { get; set; }
    public long ElectricityCurrent { get; set; }
    public long ElectricityRate { get; set; }
    public long ElectricityAmount { get; set; }
    public Guid WaterReadingId { get; set; }
    public long WaterPrevious { get; set; }
    public long WaterCurrent { get; set; }
    public long WaterRate { get; set; }
    public long WaterAmount { get; set; }
    public long ServiceFee { get; set; }
    public long Total { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public DateTimeOffset? PaidAt { get; set; }
    public DateOnly? DueDate { get; set; }
    public string? PaymentProofKey { get; set; }
    public string? PaymentProofPendingKey { get; set; }
    public DateTimeOffset? PaymentProofAt { get; set; }
    public Tenancy? Tenancy { get; set; }
}
