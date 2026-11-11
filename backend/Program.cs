using System;
using System.Linq;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using RentalManagement.Backend.Common;
using RentalManagement.Backend.Data;
using RentalManagement.Backend.Middleware;
using RentalManagement.Backend.Models.Entities;
using RentalManagement.Backend.Services;

var builder = WebApplication.CreateBuilder(args);

// 1. Kết nối SQLite
builder.Services.AddDbContext<AppDbContext>(options =>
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

                var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var isActive = await db.Users
                    .AsNoTracking()
                    .AnyAsync(u => u.Id == userId && !u.IsDeleted && u.IsActive);

                if (!isActive)
                {
                    context.Fail("Tài khoản đã bị khóa hoặc không còn tồn tại.");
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

// 3. Đăng ký Controllers & Swagger hỗ trợ JWT Bearer
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "Rental Management SOA API", Version = "v1" });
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

// 4. Cấu hình CORS cho phép Frontend gọi sang
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
    {
        policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod();
    });
});

// 5. Đăng ký các Service nghiệp vụ
builder.Services.AddScoped<IEmailService, EmailService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();

var app = builder.Build();

// Tự động tạo database SQLite (đủ 18 bảng của hệ thống) và tài khoản khởi tạo nếu chưa có
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();

    // Nếu rental.db trên máy được tạo từ bản khung cũ (chưa có đủ bảng nghiệp vụ) và chỉ có dữ liệu khởi tạo mẫu, tự động nâng cấp lại schema đầy đủ
    var conn = db.Database.GetDbConnection();
    bool hasFullSchema;
    try
    {
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('Branches', 'EmailLogs');";
        hasFullSchema = Convert.ToInt32(cmd.ExecuteScalar()) == 2;
    }
    finally
    {
        conn.Close();
    }

    if (!hasFullSchema && db.Users.Count() <= 3)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        db.Database.EnsureDeleted();
        db.Database.EnsureCreated();
    }

    if (!db.Users.Any())
    {
        db.Users.AddRange(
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
                FullName = "Chủ Nhà Trọ",
                Email = "chutro@rentalsystem.local",
                Phone = "0900000002",
                Role = UserRoles.Landlord,
                IsActive = true
            },
            new User
            {
                Username = "khachthue",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("123456"),
                FullName = "Nguyễn Văn Thuê",
                Email = "khach@rentalsystem.local",
                Phone = "0900000003",
                Role = UserRoles.Tenant,
                IsActive = true
            }
        );
        db.SaveChanges();
    }
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors("AllowFrontend");
app.UseMiddleware<SoaRequestMiddleware>();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.MapGet("/api/health", () => new { status = "Healthy", timestamp = DateTime.UtcNow });

app.MapGet("/api/health/secure", (ClaimsPrincipal user) =>
{
    return Results.Ok(ApiResponse<object>.Ok(new
    {
        message = "Hello World - Authenticated SOA Service",
        username = user.Identity?.Name,
        role = user.FindFirstValue(ClaimTypes.Role),
        timestamp = DateTime.UtcNow
    }, "Xác thực token thành công."));
}).RequireAuthorization();

app.Run();
