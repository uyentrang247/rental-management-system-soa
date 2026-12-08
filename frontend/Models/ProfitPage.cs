namespace RentalManagement.Frontend.Models;

public class ProfitPage
{
    public int Year { get; set; }
    public int Month { get; set; }
    public int OrderCount { get; set; }
    public decimal OrderValue { get; set; }
    public decimal SupplierExpenses { get; set; }
    public decimal Difference => OrderValue - SupplierExpenses;
    public string? Error { get; set; }
}
