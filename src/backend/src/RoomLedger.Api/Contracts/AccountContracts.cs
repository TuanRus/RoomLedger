using RoomLedger.Core.Domain.Enums;

namespace RoomLedger.Api.Contracts;

/**
 * Xem trước lời mời cho người chưa đăng nhập. Email đầy đủ chỉ trả cho người giữ link (token 72 giờ gửi tới chính
 * email đó) để màn đăng ký người thuê khóa cứng email; EmailMasked giữ cho màn hết hạn hoặc chỉ hiển thị.
 *
 * @author Tuấn
 * @version 1.0
 */
public record InvitePreviewResponse(string PropertyName, string RoomCode, string EmailMasked, string Email, DateTimeOffset ExpiresAt);

/**
 * Kết quả nhận lời mời.
 *
 * @author Tuấn
 * @version 1.0
 */
public record AcceptInviteResponse(Guid TenancyId, TenancyStatus Status);

/**
 * Hồ sơ người dùng hiện tại (GET /me).
 *
 * @author Tuấn
 * @version 1.0
 */
public record MeResponse(Guid UserId, string FullName, string? Email, UserRole? Role);
