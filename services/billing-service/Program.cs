using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using RentalManagement.Common;
using RentalManagement.Services.Billing.Data;
using RentalManagement.Services.Billing.Models.Entities;
using RentalManagement.Services.Billing.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpClient("AccountVerification", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["ServiceUrls:AuthService"] ?? "http://localhost:5001");
    client.Timeout = TimeSpan.FromSeconds(5);
});

// 1. Kết nối CSDL SQLite độc lập (billing.db)
builder.Services.AddDbContext<BillingDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")));

// 2. Cấu hình JWT Authentication dùng chung khóa với Auth Service (:5001)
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
    });

builder.Services.AddAuthorization();

// 3. Đăng ký HttpClient gọi liên dịch vụ SOA sang Room (:5002), Contract (:5003), Commerce (:5005)
builder.Services.AddHttpContextAccessor();

static void ForwardBearer(IServiceProvider services, HttpClient client)
{
    var authorization = services.GetRequiredService<IHttpContextAccessor>().HttpContext?.Request.Headers.Authorization.ToString();
    if (AuthenticationHeaderValue.TryParse(authorization, out var header) &&
        string.Equals(header.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase))
        client.DefaultRequestHeaders.Authorization = header;
}

builder.Services.AddHttpClient("RoomService", (services, client) =>
{
    client.BaseAddress = new Uri(builder.Configuration["ServiceUrls:RoomService"] ?? "http://localhost:5002");
    client.Timeout = TimeSpan.FromSeconds(5);
    ForwardBearer(services, client);
});
builder.Services.AddHttpClient("ContractService", (services, client) =>
{
    client.BaseAddress = new Uri(builder.Configuration["ServiceUrls:ContractService"] ?? "http://localhost:5003");
    client.Timeout = TimeSpan.FromSeconds(5);
    ForwardBearer(services, client);
});
builder.Services.AddHttpClient("CommerceService", (services, client) =>
{
    client.BaseAddress = new Uri(builder.Configuration["ServiceUrls:CommerceService"] ?? "http://localhost:5005");
    client.Timeout = TimeSpan.FromSeconds(5);
    ForwardBearer(services, client);
});

// 4. Đăng ký các Services nghiệp vụ Billing
builder.Services.AddScoped<IExternalServiceClient, ExternalServiceClient>();
builder.Services.AddScoped<IVietQrService, VietQrService>();
builder.Services.AddScoped<IMeterService, MeterService>();
builder.Services.AddScoped<IInvoiceService, InvoiceService>();
builder.Services.AddScoped<BillingRoomAccess>();
builder.Services.AddScoped<IPaymentService, PaymentService>();

// 5. Controllers (chuẩn hóa lỗi validation về ApiResponse) & Swagger UI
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
            var message = errors.Count > 0 ? string.Join(" ", errors) : "Dữ liệu đầu vào không hợp lệ.";
            return new BadRequestObjectResult(ApiResponse<object>.Fail(message, 400));
        };
    });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddScoped<IBillingReminderService, BillingReminderService>();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Rental Management - Utility Metering & Invoicing Service API",
        Version = "v1",
        Description = "Dịch vụ ghi nhận chỉ số điện/nước, tính hóa đơn chu kỳ và phát hành mã VietQR Napas247. Port 5004, CSDL billing.db."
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

// 6. CORS
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod();
    });
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
    db.Database.EnsureCreated();
    EnsureSprint2SchemaAndSeed(db);
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "Billing Service API v1");
        c.RoutePrefix = "swagger";
    });
}

app.UseCors("AllowAll");
app.UseAuthentication();
app.UseMiddleware<RentalManagement.Security.ActiveAccountMiddleware>();
app.UseAuthorization();
app.MapControllers();

app.MapGet("/api/health", () => new
{
    service = "billing-service",
    port = 5004,
    database = "billing.db",
    status = "Healthy",
    timestamp = DateTime.UtcNow
});

app.Run();

static void EnsureSprint2SchemaAndSeed(BillingDbContext db)
{
    var conn = db.Database.GetDbConnection();
    var shouldClose = conn.State != System.Data.ConnectionState.Open;
    if (shouldClose) conn.Open();
    try
    {
        var invoiceCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA table_info('Invoices');";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (!reader.IsDBNull(1)) invoiceCols.Add(reader.GetString(1));
            }
        }

        if (!invoiceCols.Contains("LandlordId"))
            db.Database.ExecuteSqlRaw("ALTER TABLE Invoices ADD COLUMN LandlordId INTEGER NOT NULL DEFAULT 0;");
        if (!invoiceCols.Contains("MaintenanceCharge"))
            db.Database.ExecuteSqlRaw("ALTER TABLE Invoices ADD COLUMN MaintenanceCharge TEXT NOT NULL DEFAULT '0';");

        var paymentCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA table_info('Payments');";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                if (!reader.IsDBNull(1)) paymentCols.Add(reader.GetString(1));
        }
        if (!paymentCols.Contains("BankTransactionReference"))
            db.Database.ExecuteSqlRaw("ALTER TABLE Payments ADD COLUMN BankTransactionReference TEXT NULL;");
        if (!paymentCols.Contains("BankTransferredAt"))
            db.Database.ExecuteSqlRaw("ALTER TABLE Payments ADD COLUMN BankTransferredAt TEXT NULL;");
        db.Database.ExecuteSqlRaw("CREATE UNIQUE INDEX IF NOT EXISTS IX_Payments_BankTransactionReference ON Payments(BankTransactionReference);");

        db.Database.ExecuteSqlRaw("""
            CREATE TABLE IF NOT EXISTS LandlordBankAccounts (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                LandlordId INTEGER NOT NULL,
                BankId TEXT NOT NULL,
                BankBin TEXT NOT NULL,
                AccountNo TEXT NOT NULL,
                AccountName TEXT NOT NULL,
                CreatedAt TEXT NOT NULL,
                UpdatedAt TEXT NULL,
                IsDeleted INTEGER NOT NULL DEFAULT 0
            );
            CREATE UNIQUE INDEX IF NOT EXISTS IX_LandlordBankAccounts_LandlordId ON LandlordBankAccounts(LandlordId);
            CREATE TABLE IF NOT EXISTS LandlordBillingSettings (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                LandlordId INTEGER NOT NULL,
                ElectricityUnitPrice TEXT NOT NULL DEFAULT '3500',
                WaterUnitPrice TEXT NOT NULL DEFAULT '15000',
                DefaultServiceCharge TEXT NOT NULL DEFAULT '100000',
                CreatedAt TEXT NOT NULL,
                UpdatedAt TEXT NULL,
                IsDeleted INTEGER NOT NULL DEFAULT 0
            );
            CREATE UNIQUE INDEX IF NOT EXISTS IX_LandlordBillingSettings_LandlordId ON LandlordBillingSettings(LandlordId);
            CREATE TABLE IF NOT EXISTS InvoiceReminderLogs (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                InvoiceId INTEGER NOT NULL,
                InvoiceCode TEXT NOT NULL,
                LandlordId INTEGER NOT NULL,
                RecipientName TEXT NOT NULL,
                RecipientEmail TEXT NOT NULL,
                RemainingAmount TEXT NOT NULL,
                Subject TEXT NOT NULL,
                Content TEXT NOT NULL,
                DeliveryMode TEXT NOT NULL,
                Status TEXT NOT NULL,
                SentAt TEXT NOT NULL,
                CreatedAt TEXT NOT NULL,
                UpdatedAt TEXT NULL,
                IsDeleted INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS IX_InvoiceReminderLogs_Landlord_Invoice ON InvoiceReminderLogs(LandlordId, InvoiceId);
            """);
    }
    finally
    {
        if (shouldClose && conn.State == System.Data.ConnectionState.Open) conn.Close();
    }

    // Seed cấu hình STK VietQR mặc định cho 3 chủ trọ mẫu (chutro=2, chutro2=4, chutro3=7)
    if (!db.LandlordBankAccounts.Any())
    {
        db.LandlordBankAccounts.AddRange(
            new LandlordBankAccount { LandlordId = 2, BankId = "MB", BankBin = "970422", AccountNo = "0905123456", AccountName = "NGUYEN MINH DUONG" },
            new LandlordBankAccount { LandlordId = 4, BankId = "VCB", BankBin = "970436", AccountNo = "0914888777", AccountName = "TRAN THI BINH MINH" },
            new LandlordBankAccount { LandlordId = 7, BankId = "ACB", BankBin = "970416", AccountNo = "0935777888", AccountName = "LE MINH QUANG" }
        );
        db.SaveChanges();
    }
}
