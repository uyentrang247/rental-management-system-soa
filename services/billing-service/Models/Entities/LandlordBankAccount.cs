using RentalManagement.Common;

namespace RentalManagement.Services.Billing.Models.Entities;

public class LandlordBankAccount : BaseEntity
{
    public long LandlordId { get; set; }
    public string BankId { get; set; } = "MB";
    public string BankBin { get; set; } = "970422";
    public string AccountNo { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
}