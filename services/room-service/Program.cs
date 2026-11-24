using System;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi.Models;
using RentalManagement.Services.Room.Data;

var builder = WebApplication.CreateBuilder(args);

// 1. Kết nối cơ sở dữ liệu SQLite độc lập cho service (room.db)
builder.Services.AddDbContext<RoomDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")));

// 2. Cấu hình Controllers & Swagger UI
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Rental Management - Room & Property Inventory Service API",
        Version = "v1",
        Description = "Dịch vụ quản lý chuỗi chi nhánh, loại phòng, danh mục phòng trọ và trạng thái phòng thời gian thực. Độc lập trên Port 5002 với CSDL SQLite room.db."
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
    var db = scope.ServiceProvider.GetRequiredService<RoomDbContext>();
    db.Database.EnsureCreated();
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "Rental Management - Room & Property Inventory Service API v1");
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
