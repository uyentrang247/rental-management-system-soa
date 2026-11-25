using System;
using System.Linq;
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

// 1. Kết nối cơ sở dữ liệu SQLite độc lập cho service (room.db)
builder.Services.AddDbContext<RoomDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")));

// 2. Đăng ký DI cho các Service nghiệp vụ (Branch & Room + Waitlist)
builder.Services.AddScoped<IBranchService, BranchService>();
builder.Services.AddScoped<IRoomService, RoomService>();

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
