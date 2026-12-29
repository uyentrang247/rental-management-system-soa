namespace RentalManagement.Frontend.Models;

public record SupplierExpenseView(long Id, int Year, int Month, string Category,
    string SupplierName, DateOnly PaidOn, long Amount, string? Note)
{
    public string CategoryLabel => Category switch
    {
        "ELECTRICITY" => "Điện EVN",
        "WATER" => "Nước",
        _ => "Khác"
    };
}

public record SupplierExpensePeriodView(int Year, int Month, List<SupplierExpenseView> Items, decimal TotalAmount);
