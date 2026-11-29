using RoomLedger.Core.Domain.Enums;

namespace RoomLedger.Api.Contracts;

/**
 * Body PUT /tenancies/{tenancyId}/opening-readings: chỉ số điện, nước ban đầu của hợp đồng (cả hai bắt buộc, không âm).
 * Ảnh hai đồng hồ đã tải lên trước đó qua POST /uploads (OPENING_ELECTRICITY, OPENING_WATER).
 *
 * @author Tuấn
 * @version 1.0
 */
public record SetOpeningReadingsRequest(long? Electricity, long? Water);

/**
 * Body POST /tenancies/{tenancyId}/opening-readings/respond: người thuê chấp nhận (CONFIRM) hoặc khiếu nại (REJECT)
 * một trong hai chỉ số. REJECT bắt buộc có kind và reason (3 đến 1000 ký tự).
 *
 * @author Tuấn
 * @version 1.0
 */
public record RespondOpeningReadingsRequest(ConfirmDecision? Decision, MeterKind? Kind, string? Reason);

/**
 * Chỉ số điện nước ban đầu trong chi tiết hợp đồng. period là tháng bắt đầu thuê (YYYY-MM, null khi hợp đồng chưa có ngày bắt đầu);
 * chỉ số của tháng này là mốc, ghi chỉ số hằng tháng bắt đầu từ tháng sau. status null nghĩa là chủ nhà chưa nhập.
 * Ảnh là presigned GET (null khi chưa có).
 *
 * @author Tuấn
 * @version 1.0
 */
public record OpeningReadingsResponse(
    string? Period,
    long? Electricity,
    long? Water,
    string? ElectricityPhotoUrl,
    string? WaterPhotoUrl,
    OpeningReadingsStatus? Status,
    MeterKind? DisputeKind,
    string? DisputeReason,
    DateTimeOffset? RespondedAt);

/** Body của POST /tenancies/{id}/opening-readings/ai-read: đồng hồ cần AI đọc (ảnh vừa tải lên). */
public record ReadOpeningPhotoRequest(MeterKind? Kind);

/**
 * Kết quả AI đọc ảnh chỉ số ban đầu. available=false: AI chưa bật; readable=false: không đọc được, nhập tay;
 * pending=true: AI (state machine trên AWS) đang đọc, FE hỏi lại sau vài giây.
 */
public record OpeningPhotoReadResponse(bool Available, bool Readable, long? Value, decimal? Confidence, string? Note, bool Pending = false);
