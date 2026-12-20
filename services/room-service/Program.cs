using System;
using System.Linq;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi.Models;
using RentalManagement.Common;
using RentalManagement.Services.Room.Data;
using RentalManagement.Services.Room.Middleware;
using RentalManagement.Services.Room.Services;

var builder = WebApplication.CreateBuilder(args);

// Dùng cùng cấu hình JWT với Auth, chỉ đọc cấu hình mẫu trong Development.
var developmentAuth = new ConfigurationBuilder();
if (builder.Environment.IsDevelopment())
    developmentAuth.AddJsonFile(Path.Combine(builder.Environment.ContentRootPath,
        "..", "auth-service", "appsettings.json"), optional: true);
var authDefaults = developmentAuth.Build();
string JwtSetting(string name) => builder.Configuration[$"Jwt:{name}"] ?? authDefaults[$"Jwt:{name}"]
    ?? throw new InvalidOperationException($"Jwt:{name} is missing.");
var jwtKey = JwtSetting("Key");
var jwtIssuer = JwtSetting("Issuer");
var jwtAudience = JwtSetting("Audience");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        RequireExpirationTime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = jwtIssuer,
        ValidAudience = jwtAudience,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
        ClockSkew = TimeSpan.Zero
    };
    options.Events = new JwtBearerEvents
    {
        OnTokenValidated = context =>
        {
            if (!long.TryParse(context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) || id <= 0)
                context.Fail("Invalid user identifier.");
            return Task.CompletedTask;
        }
    };
});
builder.Services.AddAuthorization();
builder.Services.AddHttpClient("AccountVerification", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["ServiceUrls:AuthService"] ?? "http://localhost:5001");
    client.Timeout = TimeSpan.FromSeconds(5);
});

// 1. Kết nối cơ sở dữ liệu SQLite độc lập cho service (room.db)
builder.Services.AddDbContext<RoomDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")));

// 2. Đăng ký DI cho các Service nghiệp vụ (Branch & Room + Waitlist)
builder.Services.AddScoped<IBranchService, BranchService>();
builder.Services.AddScoped<IRoomService, RoomService>();
builder.Services.AddScoped<IWaitlistService, WaitlistService>();

// 3. Cấu hình Controllers & chuẩn hóa lỗi Validation theo ApiResponse<T>
builder.Services.AddControllers()
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = context =>
        {
            var errors = context.ModelState.Values
                .SelectMany(v => v.Errors)
                .Select(e => e.ErrorMessage)
                .Where(m => !string.IsNullOrWhiteSpace(m))
                .ToList();

            var message = errors.Count > 0
                ? string.Join(" ", errors)
                : "Dữ liệu đầu vào không hợp lệ.";

            var response = ApiResponse<object>.Fail(message, 400);
            return new BadRequestObjectResult(response);
        };
    });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Rental Management - Room & Waitlist Service API",
        Version = "v1",
        Description = "Dịch vụ quản lý chuỗi chi nhánh, danh mục phòng trọ, sơ đồ trạng thái phòng và danh sách chờ thuê (Waitlist). Độc lập trên Port 5002 với CSDL SQLite room.db."
    });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        Description = "JWT do Auth Service cấp."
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

// 4. Cấu hình CORS cho giao tiếp HTTP nội bộ và Frontend
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod();
    });
});

var app = builder.Build();

// Tự động khởi tạo CSDL SQLite độc lập và seed dữ liệu mẫu nếu bảng còn trống
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<RoomDbContext>();
    db.Database.EnsureCreated();
    EnsureRoomReservationColumns(db);
    RoomDbSeeder.Seed(db);
}

app.UseMiddleware<SoaRequestMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "Rental Management - Room & Waitlist Service API v1");
        c.RoutePrefix = "swagger";
    });
}

app.UseCors("AllowAll");
app.UseAuthentication();
app.UseMiddleware<RentalManagement.Security.ActiveAccountMiddleware>();
app.UseAuthorization();
app.MapControllers();

// Health Check Endpoint
app.MapGet("/api/health", () => new
{
    service = "room-service",
    port = 5002,
    database = "room.db",
    status = "Healthy",
    timestamp = DateTime.UtcNow
});

app.Run();

static void EnsureRoomReservationColumns(RoomDbContext db)
{
    var existingColumns = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var conn = db.Database.GetDbConnection();
    var shouldClose = conn.State != System.Data.ConnectionState.Open;
    if (shouldClose) conn.Open();
    try
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA table_info('Rooms');";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            if (!reader.IsDBNull(1))
                existingColumns.Add(reader.GetString(1));
        }

        if (!existingColumns.Contains("ReservedByUserId"))
            db.Database.ExecuteSqlRaw("ALTER TABLE Rooms ADD COLUMN ReservedByUserId INTEGER NULL;");
        db.Database.ExecuteSqlRaw("CREATE UNIQUE INDEX IF NOT EXISTS IX_Rooms_ReservedByUserId ON Rooms(ReservedByUserId) WHERE ReservedByUserId IS NOT NULL AND IsDeleted = 0;");
        if (!existingColumns.Contains("ReservedUntil"))
            db.Database.ExecuteSqlRaw("ALTER TABLE Rooms ADD COLUMN ReservedUntil TEXT NULL;");
        if (!existingColumns.Contains("ReservedByName"))
            db.Database.ExecuteSqlRaw("ALTER TABLE Rooms ADD COLUMN ReservedByName TEXT NULL;");
        if (!existingColumns.Contains("ReservedByPhone"))
            db.Database.ExecuteSqlRaw("ALTER TABLE Rooms ADD COLUMN ReservedByPhone TEXT NULL;");
    }
    finally
    {
        if (shouldClose && conn.State == System.Data.ConnectionState.Open) conn.Close();
    }
}
