using System;
using System.Security.Claims;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Http;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;
using RentalManagement.Common;
using RentalManagement.Services.Commerce.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi.Models;
using RentalManagement.Services.Commerce.Data;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpClient("AccountVerification", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["ServiceUrls:AuthService"] ?? "http://localhost:5001");
    client.Timeout = TimeSpan.FromSeconds(5);
});

// 1. Kết nối cơ sở dữ liệu SQLite độc lập cho service (commerce.db)
builder.Services.AddDbContext<CommerceDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")));

// 2. Cấu hình Controllers & Swagger UI
var developmentAuth = new ConfigurationBuilder();
if (builder.Environment.IsDevelopment())
{
    developmentAuth.AddJsonFile(Path.Combine(builder.Environment.ContentRootPath,
        "..", "auth-service", "appsettings.json"), optional: true);
}
var authDefaults = developmentAuth.Build();
string? JwtSetting(string name) => builder.Configuration[$"Jwt:{name}"] ?? authDefaults[$"Jwt:{name}"];
var jwtKey = JwtSetting("Key") ?? throw new InvalidOperationException("Jwt:Key is missing.");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = JwtSetting("Issuer"),
        ValidAudience = JwtSetting("Audience"),
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey))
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
builder.Services.AddScoped<OrderService>();
builder.Services.AddScoped<MaintenanceService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddHttpClient<BillingIncomeClient>((services, client) =>
{
    client.BaseAddress = new Uri(builder.Configuration["ServiceUrls:BillingService"] ?? "http://localhost:5004");
    client.Timeout = TimeSpan.FromSeconds(8);
    var authorization = services.GetRequiredService<IHttpContextAccessor>().HttpContext?.Request.Headers.Authorization.ToString();
    if (AuthenticationHeaderValue.TryParse(authorization, out var header) && header.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase))
        client.DefaultRequestHeaders.Authorization = header;
});
builder.Services.AddHttpClient<ContractLookupClient>((services, client) =>
{
    client.BaseAddress = new Uri(builder.Configuration["ServiceUrls:ContractService"] ?? "http://localhost:5003");
    client.Timeout = TimeSpan.FromSeconds(5);
    var authorization = services.GetRequiredService<IHttpContextAccessor>().HttpContext?.Request.Headers.Authorization.ToString();
    if (AuthenticationHeaderValue.TryParse(authorization, out var header) &&
        string.Equals(header.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase))
        client.DefaultRequestHeaders.Authorization = header;
});
builder.Services.AddControllers().ConfigureApiBehaviorOptions(options =>
{
    options.InvalidModelStateResponseFactory = context =>
        new BadRequestObjectResult(ApiResponse<object>.Fail(
            string.Join(" ", context.ModelState.Values.SelectMany(value => value.Errors)
                .Select(error => error.ErrorMessage))));
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Rental Management - Commerce & Financial Settlement Service API",
        Version = "v1",
        Description = "Dịch vụ đặt tiện ích nội khu, quản lý đơn hàng dịch vụ và đối soát chi phí nhà cung cấp nhằm xác định biên lợi nhuận ròng. Độc lập trên Port 5005 với CSDL SQLite commerce.db."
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

// Tự động khởi tạo CSDL SQLite độc lập nếu chưa tồn tại
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
    db.Database.Migrate();
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "Rental Management - Commerce & Financial Settlement Service API v1");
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
    service = "commerce-service",
    port = 5005,
    database = "commerce.db",
    status = "Healthy",
    timestamp = DateTime.UtcNow
});

app.Run();
