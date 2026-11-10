using Microsoft.EntityFrameworkCore;

namespace RentalManagement.Backend.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    // Các thành viên khai báo DbSet<Entity> của mình ở đây khi phát triển tính năng
}
