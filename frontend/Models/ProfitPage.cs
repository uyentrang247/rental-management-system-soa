namespace RentalManagement.Frontend.Models;

public class ProfitPage
{
    public int Year { get; set; }
    public int Month { get; set; }
    public ProfitMonthView Selected { get; set; } = new();
    public List<ProfitMonthView> Months { get; set; } = [];
    public string? Error { get; set; }
}

public class ProfitMonthView
{
    public int Month { get; set; }
    public int OrderCount { get; set; }
    public decimal BillingRevenue { get; set; }
    public decimal OrderValue { get; set; }
    public decimal CostOfGoods { get; set; }
    public decimal SupplierExpenses { get; set; }
    public decimal MaintenanceExpenses { get; set; }
    public decimal TotalRevenue => BillingRevenue + OrderValue;
    public decimal TotalExpenses => CostOfGoods + SupplierExpenses + MaintenanceExpenses;
    public decimal NetProfit => TotalRevenue - TotalExpenses;
}
