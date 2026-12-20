namespace RentalManagement.Services.Contract.Tests;

// Các test khởi động nhiều dịch vụ thật (Auth, Room, Billing, Contract) rất nặng CPU.
// Chạy chúng tuần tự, sau các test song song, để không làm các fixture khác bị timeout
// khi gọi kiểm tra tài khoản (/api/auth/verify, timeout 5 giây) trên máy yếu.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MultiServiceCollection
{
    public const string Name = "Multi-service integration";
}
