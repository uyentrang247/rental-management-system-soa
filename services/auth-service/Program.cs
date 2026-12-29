using System;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using RentalManagement.Common;
using RentalManagement.Services.Auth.Data;
using RentalManagement.Services.Auth.Middleware;
using RentalManagement.Services.Auth.Models.Entities;
using RentalManagement.Services.Auth.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpContextAccessor();
builder.Services.AddHttpClient<RentalManagement.Services.Auth.Services.TenantOwnershipClient>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["ServiceUrls:ContractService"] ?? "http://localhost:5003");
    client.Timeout = TimeSpan.FromSeconds(5);
});

// 1. Kết nối CSDL SQLite độc lập (auth.db)
builder.Services.AddDbContext<AuthDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")));

// 2. Cấu hình JWT Authentication
var jwtKey = builder.Configuration["Jwt:Key"] ?? throw new InvalidOperationException("Jwt:Key is missing");
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey))
        };

        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var userIdStr = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                if (!long.TryParse(userIdStr, out var userId))
                {
                    context.Fail("Token không chứa định danh người dùng hợp lệ.");
                    return;
                }

                var db = context.HttpContext.RequestServices.GetRequiredService<AuthDbContext>();
                var user = await db.Users
                    .AsNoTracking()
                    .FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted && u.IsActive);

                if (user == null || string.IsNullOrEmpty(user.SecurityStamp) ||
                    user.SecurityStamp != context.Principal?.FindFirstValue("securityStamp"))
                {
                    context.Fail("Phiên đăng nhập đã hết hiệu lực hoặc tài khoản không còn hoạt động.");
                }
            },
            OnChallenge = async context =>
            {
                context.HandleResponse();
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.ContentType = "application/json; charset=utf-8";

                var message = !string.IsNullOrEmpty(context.AuthenticateFailure?.Message)
                    ? "Token không hợp lệ, đã hết hạn hoặc tài khoản đã bị khóa."
                    : "Vui lòng đăng nhập (Bearer Token) để truy cập dịch vụ này.";

                await context.Response.WriteAsJsonAsync(
                    ApiResponse<object>.Fail(message, StatusCodes.Status401Unauthorized));
            },
            OnForbidden = async context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                context.Response.ContentType = "application/json; charset=utf-8";

                await context.Response.WriteAsJsonAsync(
                    ApiResponse<object>.Fail("Bạn không có quyền thực hiện thao tác này.", StatusCodes.Status403Forbidden));
            }
        };
    });

builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options =>
{
    options.AddPolicy("AuthSensitive", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 20,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    options.OnRejected = async (context, _) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        await context.HttpContext.Response.WriteAsJsonAsync(ApiResponse<object>.Fail("Thử lại sau ít phút.", 429));
    };
});

// 3. Controllers & Swagger UI với JWT Bearer
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Rental Management - Auth & Identity Service API",
        Version = "v1",
        Description = "Dịch vụ xác thực tài khoản tập trung, cấp phát JWT, mã hóa mật khẩu BCrypt và phân quyền RBAC. Lắng nghe Port 5001, CSDL auth.db."
    });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Nhập JWT Token vào ô bên dưới"
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
            },
            Array.Empty<string>()
        }
    });
});

// 4. Cấu hình CORS
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod();
    });
});

// 5. Đăng ký Services nghiệp vụ Auth
builder.Services.AddScoped<IEmailService, EmailService>();
builder.Services.AddScoped<IAuthChallengeService, AuthChallengeService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();

var app = builder.Build();

// Tự động khởi tạo CSDL auth.db và tài khoản mẫu nếu chưa có
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
    db.Database.EnsureCreated();
    // Existing SQLite databases predate the security-stamp column.
    var connection = db.Database.GetDbConnection();
    connection.Open();
    bool hasSecurityStamp;
    using (var command = connection.CreateCommand())
    {
        command.CommandText = "PRAGMA table_info(Users)";
        using var reader = command.ExecuteReader();
        hasSecurityStamp = false;
        while (reader.Read())
            if (reader.GetString(1) == "SecurityStamp") hasSecurityStamp = true;
    }
    connection.Close();
    if (!hasSecurityStamp)
        db.Database.ExecuteSqlRaw("ALTER TABLE Users ADD COLUMN SecurityStamp TEXT NOT NULL DEFAULT '';");
    db.Database.ExecuteSqlRaw("UPDATE Users SET SecurityStamp = lower(hex(randomblob(16))) WHERE SecurityStamp = '';");
    // EnsureCreated does not extend an existing SQLite schema.
    db.Database.ExecuteSqlRaw("""
        CREATE TABLE IF NOT EXISTS AuthChallenges (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            UserId INTEGER NOT NULL,
            Purpose TEXT NOT NULL,
            ChallengeId TEXT NOT NULL,
            TokenHash TEXT NOT NULL,
            CreatedAt TEXT NOT NULL,
            ExpiresAt TEXT NOT NULL,
            UsedAt TEXT NULL,
            FailedAttempts INTEGER NOT NULL DEFAULT 0
        );
        """);
    db.Database.ExecuteSqlRaw("CREATE UNIQUE INDEX IF NOT EXISTS IX_AuthChallenges_ChallengeId ON AuthChallenges (ChallengeId);");
    db.Database.ExecuteSqlRaw("CREATE INDEX IF NOT EXISTS IX_AuthChallenges_UserId_Purpose_CreatedAt ON AuthChallenges (UserId, Purpose, CreatedAt);");
    db.Database.ExecuteSqlRaw("DELETE FROM AuthChallenges WHERE ExpiresAt < {0};", DateTime.UtcNow.AddDays(-30));

    var seedUsers = new[]
    {
        new User
        {
            Username = "admin",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("123456"),
            FullName = "Quản Trị Viên",
            Email = "admin@rentalsystem.local",
            Phone = "0900000001",
            Role = UserRoles.Admin,
            IsActive = true
        },
        new User
        {
            Username = "chutro",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("123456"),
            FullName = "Nguyễn Minh Dương (Chuỗi Ánh Dương)",
            Email = "chutro@rentalsystem.local",
            Phone = "0905123456",
            Role = UserRoles.Landlord,
            IsActive = true
        },
        new User
        {
            Username = "khachthue",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("123456"),
            FullName = "Nguyễn Văn Thuê",
            Email = "khach@rentalsystem.local",
            Phone = "0905111222",
            Role = UserRoles.Tenant,
            IsActive = true
        },
        new User
        {
            Username = "chutro2",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("123456"),
            FullName = "Trần Thị Bình Minh (Nhà Trọ Bình Minh)",
            Email = "chutro2@rentalsystem.local",
            Phone = "0914888777",
            Role = UserRoles.Landlord,
            IsActive = true
        },
        new User
        {
            Username = "khachthue2",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("123456"),
            FullName = "Lê Thị Minh Anh",
            Email = "minhanh.le@rentalsystem.local",
            Phone = "0914222333",
            Role = UserRoles.Tenant,
            IsActive = true
        },
        new User
        {
            Username = "khachthue3",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("123456"),
            FullName = "Phạm Quốc Bảo",
            Email = "quocbao.pham@rentalsystem.local",
            Phone = "0988333444",
            Role = UserRoles.Tenant,
            IsActive = true
        },
        new User
        {
            Username = "chutro3",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("123456"),
            FullName = "Lê Minh Quang (Khu Trọ Cao Cấp Hoa Sen)",
            Email = "chutro3@rentalsystem.local",
            Phone = "0935777888",
            Role = UserRoles.Landlord,
            IsActive = true
        },
        new User
        {
            Username = "khachthue4",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("123456"),
            FullName = "Đỗ Hoàng Nam",
            Email = "hoangnam.do@rentalsystem.local",
            Phone = "0935666777",
            Role = UserRoles.Tenant,
            IsActive = true
        }
    };

    var existingUsernames = db.Users.Select(u => u.Username).ToHashSet(StringComparer.OrdinalIgnoreCase);
    var missingUsers = seedUsers.Where(u => !existingUsernames.Contains(u.Username)).ToList();
    if (missingUsers.Count > 0)
    {
        db.Users.AddRange(missingUsers);
        db.SaveChanges();
    }
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "Auth Service API v1");
        c.RoutePrefix = "swagger";
    });
}

app.UseCors("AllowAll");
app.UseRateLimiter();
app.UseMiddleware<SoaRequestMiddleware>();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.MapGet("/api/health", () => new
{
    service = "auth-service",
    port = 5001,
    database = "auth.db",
    status = "Healthy",
    timestamp = DateTime.UtcNow
});

app.MapGet("/api/health/secure", (ClaimsPrincipal user) =>
{
    return Results.Ok(ApiResponse<object>.Ok(new
    {
        message = "Authenticated SOA Service",
        username = user.Identity?.Name,
        role = user.FindFirstValue(ClaimTypes.Role),
        timestamp = DateTime.UtcNow
    }, "Xác thực token thành công."));
}).RequireAuthorization();

app.Run();
