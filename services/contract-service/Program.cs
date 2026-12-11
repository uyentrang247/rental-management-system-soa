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
builder.Services.AddScoped<IContractOrchestrationService, ContractOrchestrationService>();

// 2. Cấu hình Controllers & Swagger UI
builder.Services.AddControllers(options => options.Filters.AddService<SoaOperationFilter>())
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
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

    if (db.TenantProfiles.Count() < 5)
    {
        var t1 = new TenantProfile
        {
            FullName = "Nguyễn Văn An",
            PhoneNumber = "0905111222",
            LandlordId = 1,
            IdentityCard = "052099001122",
            Email = "an.nguyen@gmail.com",
            Hometown = "Quy Nhơn, Bình Định",
            CreatedAt = DateTime.UtcNow.AddDays(-20)
        };
        var t2 = new TenantProfile
        {
            FullName = "Trần Thị Bảo Ngọc",
            PhoneNumber = "0914222333",
            LandlordId = 1,
            IdentityCard = "052301003344",
            Email = "ngoc.tran@gmail.com",
            Hometown = "Tuy Phước, Bình Định",
            CreatedAt = DateTime.UtcNow.AddDays(-18)
        };
        var t3 = new TenantProfile
        {
            FullName = "Lê Hoàng Minh",
            PhoneNumber = "0988333444",
            LandlordId = 1,
            IdentityCard = "052098005566",
            Email = "minh.le@gmail.com",
            Hometown = "An Nhơn, Bình Định",
            CreatedAt = DateTime.UtcNow.AddDays(-15)
        };
        var t4 = new TenantProfile
        {
            FullName = "Phạm Thu Thảo",
            PhoneNumber = "0935444555",
            LandlordId = 1,
            IdentityCard = "054302007788",
            Email = "thao.pham@gmail.com",
            Hometown = "Tuy Hòa, Phú Yên",
            CreatedAt = DateTime.UtcNow.AddDays(-10)
        };
        var t5 = new TenantProfile
        {
            FullName = "Võ Quốc Huy",
            PhoneNumber = "0977555666",
            LandlordId = 1,
            IdentityCard = "051097009900",
            Email = "huy.vo@gmail.com",
            Hometown = "Đức Phổ, Quảng Ngãi",
            CreatedAt = DateTime.UtcNow.AddDays(-7)
        };
        var t6 = new TenantProfile
        {
            FullName = "Đặng Mỹ Linh",
            PhoneNumber = "0966777888",
            LandlordId = 1,
            IdentityCard = "052303002244",
            Email = "linh.dang@gmail.com",
            Hometown = "Hoài Nhơn, Bình Định",
            CreatedAt = DateTime.UtcNow.AddDays(-3)
        };

        db.TenantProfiles.AddRange(t1, t2, t3, t4, t5, t6);
        db.SaveChanges();

        }
    if (db.TenancyContracts.Count() < 4)
        {
            var contracts = new List<TenancyContract>
            {
                new()
                {
                    ContractCode = "HD-202611-101",
                    LandlordId = 1,
                    BranchId = 1,
                    RoomId = 1,
                    RoomCode = "P.101",
                    RoomMaxOccupants = 2,
                    TenantId = db.TenantProfiles.OrderBy(x => x.Id).Skip(0).First().Id,
                    StartDate = DateTime.UtcNow.AddMonths(-2),
                    EndDate = DateTime.UtcNow.AddMonths(10),
                    MonthlyRent = 2500000m,
                    DepositAmount = 2500000m,
                    BillingCycleDay = 5,
                    Status = "ACTIVE",
                    CreatedAt = DateTime.UtcNow.AddMonths(-2)
                },
                new()
                {
                    ContractCode = "HD-202611-102",
                    LandlordId = 1,
                    BranchId = 1,
                    RoomId = 2,
                    RoomCode = "P.102",
                    RoomMaxOccupants = 3,
                    TenantId = db.TenantProfiles.OrderBy(x => x.Id).Skip(1).First().Id,
                    StartDate = DateTime.UtcNow.AddMonths(-1),
                    EndDate = DateTime.UtcNow.AddMonths(5),
                    MonthlyRent = 2800000m,
                    DepositAmount = 2800000m,
                    BillingCycleDay = 10,
                    Status = "ACTIVE",
                    CreatedAt = DateTime.UtcNow.AddMonths(-1)
                },
                new()
                {
                    ContractCode = "HD-202611-103",
                    LandlordId = 1,
                    BranchId = 1,
                    RoomId = 3,
                    RoomCode = "P.201",
                    RoomMaxOccupants = 2,
                    TenantId = db.TenantProfiles.OrderBy(x => x.Id).Skip(2).First().Id,
                    StartDate = DateTime.UtcNow.AddDays(-12),
                    EndDate = DateTime.UtcNow.AddMonths(12),
                    MonthlyRent = 3200000m,
                    DepositAmount = 3200000m,
                    BillingCycleDay = 15,
                    Status = "ACTIVE",
                    CreatedAt = DateTime.UtcNow.AddDays(-12)
                },
                new()
                {
                    ContractCode = "HD-202611-104",
                    LandlordId = 1,
                    BranchId = 1,
                    RoomId = 4,
                    RoomCode = "P.202",
                    RoomMaxOccupants = 2,
                    TenantId = db.TenantProfiles.OrderBy(x => x.Id).Skip(3).First().Id,
                    StartDate = DateTime.UtcNow.AddDays(2),
                    EndDate = DateTime.UtcNow.AddMonths(6),
                    MonthlyRent = 2400000m,
                    DepositAmount = 2400000m,
                    BillingCycleDay = 1,
                    Status = "DRAFT",
                    CreatedAt = DateTime.UtcNow.AddDays(-2)
                }
            };
            db.TenancyContracts.AddRange(contracts);
            db.SaveChanges();
    }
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
