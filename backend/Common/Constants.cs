namespace RentalManagement.Backend.Common;

public static class UserRoles
{
    public const string Admin = "ADMIN";
    public const string Landlord = "LANDLORD";
    public const string Tenant = "TENANT";
}

public static class RoomStatuses
{
    public const string Available = "AVAILABLE";
    public const string Rented = "RENTED";
    public const string Maintenance = "MAINTENANCE";
}

public static class ContractStatuses
{
    public const string Draft = "DRAFT";
    public const string Active = "ACTIVE";
    public const string Expired = "EXPIRED";
    public const string Terminated = "TERMINATED";
}

public static class InvoiceStatuses
{
    public const string Unpaid = "UNPAID";
    public const string PartiallyPaid = "PARTIALLY_PAID";
    public const string Paid = "PAID";
    public const string Overdue = "OVERDUE";
}

