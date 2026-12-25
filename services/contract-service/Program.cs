using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Data.Sqlite;
using RentalManagement.Services.Contract.Monitoring;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.Http;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi.Models;
using RentalManagement.Services.Contract.Data;
using RentalManagement.Services.Contract.Models.Entities;
using RentalManagement.Services.Contract.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpClient("AccountVerification", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["ServiceUrls:AuthService"] ?? "http://localhost:5001");
    client.Timeout = TimeSpan.FromSeconds(5);
});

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

// 1. Kết nối cơ sở dữ liệu SQLite độc lập cho service (contract.db)
builder.Services.AddDbContext<ContractDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")));

// 1.1. Đăng ký HttpClient gọi sang các Microservice khác (SOA Loose Coupling)
builder.Services.AddTransient<SoaCorrelationHandler>();
builder.Services.AddHttpClient("AuthService", (services, client) =>
{
    client.BaseAddress = new Uri(builder.Configuration["ServiceUrls:AuthService"] ?? "http://localhost:5001");
    var authorization = services.GetRequiredService<IHttpContextAccessor>().HttpContext?.Request.Headers.Authorization.ToString();
    if (AuthenticationHeaderValue.TryParse(authorization, out var header) &&
        string.Equals(header.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase))
        client.DefaultRequestHeaders.Authorization = header;
}).AddHttpMessageHandler<SoaCorrelationHandler>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddHttpClient("RoomService", (services, client) =>
{
    client.BaseAddress = new Uri(builder.Configuration["ServiceUrls:RoomService"] ?? "http://localhost:5002");
    var authorization = services.GetRequiredService<IHttpContextAccessor>().HttpContext?.Request.Headers.Authorization.ToString();
    if (AuthenticationHeaderValue.TryParse(authorization, out var header) &&
        string.Equals(header.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase))
        client.DefaultRequestHeaders.Authorization = header;
}).AddHttpMessageHandler<SoaCorrelationHandler>();
builder.Services.AddHttpClient("BillingService", (services, client) =>
{
    client.BaseAddress = new Uri(builder.Configuration["ServiceUrls:BillingService"] ?? "http://localhost:5004");
    var authorization = services.GetRequiredService<IHttpContextAccessor>().HttpContext?.Request.Headers.Authorization.ToString();
    if (AuthenticationHeaderValue.TryParse(authorization, out var header) &&
        string.Equals(header.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase))
        client.DefaultRequestHeaders.Authorization = header;
}).AddHttpMessageHandler<SoaCorrelationHandler>();

// 1.2. Đăng ký các Sub-services & Orchestration Service của Contract Service
var journalConnection = builder.Configuration.GetConnectionString("SoaJournal");
if (string.IsNullOrWhiteSpace(journalConnection))
{
    var journalSettings = new SqliteConnectionStringBuilder(builder.Configuration.GetConnectionString("DefaultConnection"));
    journalSettings.DataSource += ".soa.db";
    journalConnection = journalSettings.ToString();
}
builder.Services.AddDbContext<SoaJournalDb>(options => options.UseSqlite(journalConnection));
builder.Services.AddScoped<SoaJournal>();
builder.Services.AddScoped<SoaOperationFilter>();
builder.Services.AddSingleton<ContractOperationGate>();
builder.Services.AddScoped<ExternalServiceClient>();
builder.Services.AddScoped<IExternalServiceClient, TracedExternalClient>();
builder.Services.AddScoped<ITenantSubService, TenantSubService>();
builder.Services.AddScoped<IContractMemberSubService, ContractMemberSubService>();
builder.Services.AddScoped<IHandoverSubService, HandoverSubService>();
builder.Services.AddScoped<IDepositSubService, DepositSubService>();
builder.Services.AddScoped<IMoveOutSubService, MoveOutSubService>();
builder.Services.AddScoped<IContractOrchestrationService, ContractOrchestrationService>();
builder.Services.AddScoped<IRenewalRequestSubService, RenewalRequestSubService>();

// 2. Cấu hình Controllers & Swagger UI
builder.Services.AddControllers(options => options.Filters.AddService<SoaOperationFilter>())
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
    })
    // Lỗi nhập liệu: giữ nguyên "errors" và thêm "message" để giao diện báo đúng lý do
    .ConfigureApiBehaviorOptions(options => options.InvalidModelStateResponseFactory = context =>
    {
        var problem = new Microsoft.AspNetCore.Mvc.ValidationProblemDetails(context.ModelState);
        problem.Extensions["success"] = false;
        problem.Extensions["statusCode"] = 400;
        problem.Extensions["message"] = problem.Errors.Keys.Any(key => key.StartsWith('$'))
            ? "Dữ liệu gửi lên không đúng định dạng."
            : string.Join(" ", problem.Errors.SelectMany(error => error.Value).Distinct().Select(text => text.TrimEnd('.') + "."));
        return new Microsoft.AspNetCore.Mvc.BadRequestObjectResult(problem);
    });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Rental Management - Tenancy Contract Service API",
        Version = "v1",
        Description = "Dịch vụ quản lý vòng đời hợp đồng thuê trọ, khách ký đại diện, danh sách cư dân ở ghép và biên bản bàn giao tài sản. Độc lập trên Port 5003 với CSDL SQLite contract.db."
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

// 3. Cấu hình CORS cho giao tiếp HTTP nội bộ và Frontend
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod();
    });
});

var app = builder.Build();
using (var journalScope = app.Services.CreateScope())
    journalScope.ServiceProvider.GetRequiredService<SoaJournalDb>().Database.EnsureCreated();

// Tự động khởi tạo CSDL SQLite độc lập nếu chưa tồn tại & nạp dữ liệu mẫu phong phú
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ContractDbContext>();
    db.Database.EnsureCreated();
    await ContractRoomReservation.EnsureIndexAsync(db);
    await LeaseLifecycleSchema.EnsureAsync(db);

    if (db.TenantProfiles.Count() < 5)
    {
        var t1 = new TenantProfile
        {
            UserId = 3, // khachthue - Chuỗi Ánh Dương (CS An Dương Vương)
            FullName = "Nguyễn Văn Thuê",
            PhoneNumber = "0905111222",
            LandlordId = 2,
            IdentityCard = "052099001122",
            Email = "khach@rentalsystem.local",
            Hometown = "Quy Nhơn, Bình Định",
            CreatedAt = DateTime.UtcNow.AddDays(-20)
        };
        var t2 = new TenantProfile
        {
            UserId = 5, // khachthue2 - Chuỗi Ánh Dương (CS Ngô Mây)
            FullName = "Lê Thị Minh Anh",
            PhoneNumber = "0914222333",
            LandlordId = 2,
            IdentityCard = "052301003344",
            Email = "minhanh.le@rentalsystem.local",
            Hometown = "Tuy Phước, Bình Định",
            CreatedAt = DateTime.UtcNow.AddDays(-18)
        };
        var t3 = new TenantProfile
        {
            UserId = 6, // khachthue3 - Nhà Trọ Bình Minh (CS Ghềnh Ráng)
            FullName = "Phạm Quốc Bảo",
            PhoneNumber = "0988333444",
            LandlordId = 4,
            IdentityCard = "052098005566",
            Email = "quocbao.pham@rentalsystem.local",
            Hometown = "An Nhơn, Bình Định",
            CreatedAt = DateTime.UtcNow.AddDays(-15)
        };
        var t4 = new TenantProfile
        {
            FullName = "Phạm Thu Thảo",
            PhoneNumber = "0935444555",
            LandlordId = 2,
            IdentityCard = "054302007788",
            Email = "thao.pham@gmail.com",
            Hometown = "Tuy Hòa, Phú Yên",
            CreatedAt = DateTime.UtcNow.AddDays(-10)
        };
        var t5 = new TenantProfile
        {
            FullName = "Võ Quốc Huy",
            PhoneNumber = "0977555666",
            LandlordId = 2,
            IdentityCard = "051097009900",
            Email = "huy.vo@gmail.com",
            Hometown = "Đức Phổ, Quảng Ngãi",
            CreatedAt = DateTime.UtcNow.AddDays(-7)
        };
        var t6 = new TenantProfile
        {
            FullName = "Đặng Mỹ Linh",
            PhoneNumber = "0966777888",
            LandlordId = 4,
            IdentityCard = "052303002244",
            Email = "linh.dang@gmail.com",
            Hometown = "Hoài Nhơn, Bình Định",
            CreatedAt = DateTime.UtcNow.AddDays(-3)
        };
        var t7 = new TenantProfile
        {
            UserId = 8, // khachthue4 - Khu Trọ Cao Cấp Hoa Sen (CS Xuân Diệu)
            FullName = "Đỗ Hoàng Nam",
            PhoneNumber = "0935666777",
            LandlordId = 7,
            IdentityCard = "052096008899",
            Email = "hoangnam.do@rentalsystem.local",
            Hometown = "Pleiku, Gia Lai",
            CreatedAt = DateTime.UtcNow.AddDays(-5)
        };

        db.TenantProfiles.AddRange(t1, t2, t3, t4, t5, t6, t7);
        db.SaveChanges();
    }
    if (db.TenancyContracts.Count() < 4)
    {
        var contracts = new List<TenancyContract>
        {
            new()
            {
                Id = 1001, // khớp ActiveContractId trong seed room-service
                ContractCode = "HD-202611-101",
                LandlordId = 2,
                BranchId = 1,
                RoomId = 2,
                RoomCode = "P102",
                RoomMaxOccupants = 3,
                TenantId = db.TenantProfiles.OrderBy(x => x.Id).Skip(0).First().Id,
                StartDate = DateTime.UtcNow.AddMonths(-2),
                EndDate = DateTime.UtcNow.AddMonths(10),
                MonthlyRent = 2600000m,
                DepositAmount = 2600000m,
                BillingCycleDay = 5,
                Status = "ACTIVE",
                CreatedAt = DateTime.UtcNow.AddMonths(-2)
            },
            new()
            {
                Id = 1003, // khớp ActiveContractId trong seed room-service
                ContractCode = "HD-202611-102",
                LandlordId = 2,
                BranchId = 2,
                RoomId = 7,
                RoomCode = "B102",
                RoomMaxOccupants = 4,
                TenantId = db.TenantProfiles.OrderBy(x => x.Id).Skip(1).First().Id,
                StartDate = DateTime.UtcNow.AddMonths(-1),
                EndDate = DateTime.UtcNow.AddMonths(2), // sắp hết hạn, để demo khách xin gia hạn
                MonthlyRent = 3500000m,
                DepositAmount = 3500000m,
                BillingCycleDay = 5,
                Status = "ACTIVE",
                CreatedAt = DateTime.UtcNow.AddMonths(-1)
            },
            new()
            {
                Id = 1004, // khớp ActiveContractId trong seed room-service
                ContractCode = "HD-202611-103",
                LandlordId = 4,
                BranchId = 3,
                RoomId = 9,
                RoomCode = "BM101",
                RoomMaxOccupants = 2,
                TenantId = db.TenantProfiles.OrderBy(x => x.Id).Skip(2).First().Id,
                StartDate = DateTime.UtcNow.AddDays(-12),
                EndDate = DateTime.UtcNow.AddMonths(12),
                MonthlyRent = 2500000m,
                DepositAmount = 2500000m,
                BillingCycleDay = 7,
                Status = "ACTIVE",
                CreatedAt = DateTime.UtcNow.AddDays(-12)
            },
            new()
            {
                Id = 1006, // HĐ nháp, phòng P101 còn trống nên room-service không giữ mã HĐ
                ContractCode = "HD-202611-104",
                LandlordId = 2,
                BranchId = 1,
                RoomId = 1,
                RoomCode = "P101",
                RoomMaxOccupants = 2,
                TenantId = db.TenantProfiles.OrderBy(x => x.Id).Skip(3).First().Id,
                StartDate = DateTime.UtcNow.AddDays(2),
                EndDate = DateTime.UtcNow.AddMonths(6),
                MonthlyRent = 2200000m,
                DepositAmount = 2200000m,
                BillingCycleDay = 5,
                Status = "DRAFT",
                CreatedAt = DateTime.UtcNow.AddDays(-2)
            },
            new()
            {
                Id = 1005, // khớp ActiveContractId trong seed room-service
                ContractCode = "HD-202611-105",
                LandlordId = 7,
                BranchId = 4,
                RoomId = 12,
                RoomCode = "HS301",
                RoomMaxOccupants = 2,
                TenantId = db.TenantProfiles.OrderBy(x => x.Id).Skip(6).First().Id,
                StartDate = DateTime.UtcNow.AddDays(-5),
                EndDate = DateTime.UtcNow.AddMonths(12),
                MonthlyRent = 4200000m,
                DepositAmount = 8400000m,
                BillingCycleDay = 10,
                Status = "ACTIVE",
                CreatedAt = DateTime.UtcNow.AddDays(-5)
            }
        };
        db.TenancyContracts.AddRange(contracts);
        db.SaveChanges();
    }
    await LeaseLifecycleSchema.BackfillReceiptsAsync(db);
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "Rental Management - Tenancy Contract Service API v1");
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
    service = "contract-service",
    port = 5003,
    database = "contract.db",
    status = "Healthy",
    timestamp = DateTime.UtcNow
});

app.Run();
