using Amazon.CognitoIdentityProvider;
using Amazon.CognitoIdentityProvider.Model;
using Amazon.Lambda.CognitoEvents;
using Amazon.Lambda.Core;
using Npgsql;
using RoomLedger.Core.Domain.Enums;
using RoomLedger.Core.Services;
using RoomLedger.Functions.Shared;

namespace RoomLedger.Functions.PostConfirmation;

/**
 * Trigger PostConfirmation của User Pool roomledger-{stage}-users (BR-01 RULE 5, BR-04 RULE 2).
 * Gán group landlord, hoặc tenant khi người dùng đăng ký từ link mời hợp lệ có cùng email
 * (FE gửi clientMetadata.inviteToken lúc ConfirmSignUp), rồi tạo bản ghi app_user.
 * Chạy trong VPC: RDS qua IAM auth, Cognito qua Interface endpoint.
 *
 * Cognito chỉ chờ trigger 5 giây rồi gọi lại. Vì vậy trigger dùng SQL thuần qua Npgsql (không dựng model EF Core,
 * lần chạy lạnh mất ~6 giây chỉ riêng EF), và gán group song song với INSERT app_user.
 *
 * @author Tuấn
 * @version 1.1
 */
public class Function
{
    private static readonly AmazonCognitoIdentityProviderClient Cognito = new();

    /**
     * Xử lý sự kiện; lỗi được ném ra để Cognito báo xác minh thất bại thay vì tạo user thiếu group.
     *
     * @author Tuấn
     * @version 1.1
     */
    public async Task<CognitoPostConfirmationEvent> HandleAsync(CognitoPostConfirmationEvent input, ILambdaContext context)
    {
        // Quên mật khẩu cũng gọi PostConfirmation: không gán lại group
        if (input.TriggerSource != "PostConfirmation_ConfirmSignUp")
        {
            return input;
        }

        var attrs = input.Request.UserAttributes;
        var sub = Guid.Parse(attrs["sub"]);
        var email = attrs.GetValueOrDefault("email", "").Trim().ToLowerInvariant();
        var name = attrs.GetValueOrDefault("name", "").Trim();
        var inviteToken = input.Request.ClientMetadata?.GetValueOrDefault("inviteToken");

        var sw = System.Diagnostics.Stopwatch.StartNew();
        await using var conn = await FunctionDb.Source.OpenConnectionAsync();
        var connectMs = sw.ElapsedMilliseconds;
        var role = await IsValidInviteAsync(conn, inviteToken, email) ? UserRole.Tenant : UserRole.Landlord;
        var inviteMs = sw.ElapsedMilliseconds - connectMs;

        // Gán group và tạo hồ sơ chạy song song; cả hai đều idempotent khi Cognito gọi lại
        var addGroup = Cognito.AdminAddUserToGroupAsync(new AdminAddUserToGroupRequest
        {
            UserPoolId = input.UserPoolId,
            Username = input.UserName,
            GroupName = role == UserRole.Tenant ? "tenant" : "landlord",
        });
        var insert = InsertAppUserAsync(conn, sub, email, name, role);
        await Task.WhenAll(addGroup, insert);

        context.Logger.LogInformation(
            $"PostConfirmation role={role} connectMs={connectMs} inviteMs={inviteMs} groupAndInsertMs={sw.ElapsedMilliseconds - connectMs - inviteMs}");
        return input;
    }

    private static async Task<bool> IsValidInviteAsync(NpgsqlConnection conn, string? token, string email)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        await using var cmd = new NpgsqlCommand(
            "SELECT email, expires_at, used_at, revoked_at FROM invite WHERE token_hash = $1 LIMIT 1", conn);
        cmd.Parameters.AddWithValue(InviteService.HashToken(token));
        await using var r = await cmd.ExecuteReaderAsync();
        if (!await r.ReadAsync())
        {
            return false;
        }

        var invitedEmail = r.GetString(0);
        var expiresAt = r.GetFieldValue<DateTimeOffset>(1);
        DateTimeOffset? usedAt = r.IsDBNull(2) ? null : r.GetFieldValue<DateTimeOffset>(2);
        DateTimeOffset? revokedAt = r.IsDBNull(3) ? null : r.GetFieldValue<DateTimeOffset>(3);
        return InviteService.IsUsable(usedAt, revokedAt, expiresAt, DateTimeOffset.UtcNow)
            && string.Equals(invitedEmail, email, StringComparison.OrdinalIgnoreCase);
    }

    // ON CONFLICT DO NOTHING: Cognito có thể gọi lại trigger, GET /me cũng có thể đã tạo bù hồ sơ
    private static async Task InsertAppUserAsync(NpgsqlConnection conn, Guid sub, string email, string name, UserRole role)
    {
        var now = DateTimeOffset.UtcNow;
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO app_user (id, email, full_name, role, created_at, updated_at, created_by, updated_by)
            VALUES ($1, $2, $3, $4, $5, $5, $1, $1)
            ON CONFLICT (id) DO NOTHING
            """, conn);
        cmd.Parameters.AddWithValue(sub);
        cmd.Parameters.AddWithValue(email);
        cmd.Parameters.AddWithValue(name[..Math.Min(name.Length, 100)]);
        cmd.Parameters.AddWithValue(role == UserRole.Tenant ? "TENANT" : "LANDLORD");
        cmd.Parameters.AddWithValue(now);
        await cmd.ExecuteNonQueryAsync();
    }
}
