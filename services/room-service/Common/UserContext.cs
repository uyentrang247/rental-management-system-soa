using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace RentalManagement.Services.Room.Common;

/// <summary>
/// Ngữ cảnh người dùng hiện tại phục vụ phân quyền RBAC chuẩn SOA.
/// Hỗ trợ đọc từ JWT Claims (khi đã xác thực Bearer Token) hoặc HTTP Headers chuẩn Gateway (X-User-Id, X-User-Role).
/// </summary>
public class UserContext
{
    public long UserId { get; set; } = 1;
    public string Role { get; set; } = UserRoles.Landlord;
    public bool IsAuthenticated { get; set; }

    public bool IsAdmin => string.Equals(Role, UserRoles.Admin, System.StringComparison.OrdinalIgnoreCase);
    public bool IsLandlord => string.Equals(Role, UserRoles.Landlord, System.StringComparison.OrdinalIgnoreCase);
    public bool IsTenant => string.Equals(Role, UserRoles.Tenant, System.StringComparison.OrdinalIgnoreCase);

    public static UserContext FromHttpContext(HttpContext? httpContext)
    {
        if (httpContext == null)
        {
            return new UserContext { UserId = 1, Role = UserRoles.Landlord, IsAuthenticated = false };
        }

        var user = httpContext.User;
        if (user?.Identity?.IsAuthenticated == true)
        {
            var idClaim = user.FindFirst(ClaimTypes.NameIdentifier)?.Value
                          ?? user.FindFirst("sub")?.Value
                          ?? user.FindFirst("userId")?.Value;
            var roleClaim = user.FindFirst(ClaimTypes.Role)?.Value
                            ?? user.FindFirst("role")?.Value
                            ?? UserRoles.Tenant;

            return new UserContext
            {
                UserId = long.TryParse(idClaim, out var uid) ? uid : 1,
                Role = roleClaim.ToUpperInvariant(),
                IsAuthenticated = true
            };
        }

        // Hỗ trợ truyền ngữ cảnh qua Gateway/Frontend headers khi tích hợp giữa các microservices
        var headerRole = httpContext.Request.Headers["X-User-Role"].ToString();
        var headerUserId = httpContext.Request.Headers["X-User-Id"].ToString();

        var parsedUserId = long.TryParse(headerUserId, out var id) && id > 0 ? id : 1;
        var normalizedRole = !string.IsNullOrWhiteSpace(headerRole)
            ? headerRole.Trim().ToUpperInvariant()
            : UserRoles.Landlord;

        return new UserContext
        {
            UserId = parsedUserId,
            Role = normalizedRole,
            IsAuthenticated = !string.IsNullOrWhiteSpace(headerRole)
        };
    }
}
