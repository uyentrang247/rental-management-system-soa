namespace RentalManagement.Frontend.Models;

public static class InputRules
{
    // Viết dạng loại trừ để chạy được cả kiểm tra phía trình duyệt; contract-service vẫn kiểm tra lại
    public const string PersonName = @"^[^0-9@#$%^&*()_+=<>?/\\|{}\[\]!~`;:,""]+$";
}
