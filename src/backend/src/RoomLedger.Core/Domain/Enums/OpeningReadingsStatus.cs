namespace RoomLedger.Core.Domain.Enums;

/**
 * Trạng thái chỉ số điện nước ban đầu ghi trong hợp đồng.
 * Lưu trong database và trả ra API dạng UPPER_SNAKE_CASE.
 *
 * @author Tuấn
 * @version 1.0
 */
public enum OpeningReadingsStatus
{
    PendingConfirm,
    Confirmed,
    Disputed,
}
