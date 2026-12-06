using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace RentalManagement.Services.Room.Common;

/// <summary>
/// Ngữ cảnh người dùng hiện tại phục vụ phân quyền RBAC chuẩn SOA.
/// Chỉ đọc danh tính từ JWT Claims đã được middleware xác thực.
/// </summary>
public class UserContext
{
    public long UserId { get; set; }
    public string Role { get; set; } = string.Empty;
    public bool IsAuthenticated { get; set; }

    public bool IsAdmin => string.Equals(Role, UserRoles.Admin, System.StringComparison.OrdinalIgnoreCase);
    public bool IsLandlord => string.Equals(Role, UserRoles.Landlord, System.StringComparison.OrdinalIgnoreCase);
    public bool IsTenant => string.Equals(Role, UserRoles.Tenant, System.StringComparison.OrdinalIgnoreCase);

    public static UserContext FromHttpContext(HttpContext? httpContext)
    {
        if (httpContext == null)
        {
            return new UserContext();
        }

        var user = httpContext.User;
        if (user?.Identity?.IsAuthenticated == true)
        {
            var idClaim = user.FindFirst(ClaimTypes.NameIdentifier)?.Value
                          ?? user.FindFirst("sub")?.Value
                          ?? user.FindFirst("userId")?.Value;
            var roleClaim = user.FindFirst(ClaimTypes.Role)?.Value
                            ?? user.FindFirst("role")?.Value;

            if (!long.TryParse(idClaim, out var uid) || uid <= 0 || string.IsNullOrWhiteSpace(roleClaim))
                return new UserContext();

            return new UserContext
            {
                UserId = uid,
                Role = roleClaim.ToUpperInvariant(),
                IsAuthenticated = true
            };
        }

        return new UserContext();
    }
}
