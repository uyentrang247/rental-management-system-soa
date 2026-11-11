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
    public const string Occupied = "OCCUPIED";
    public const string Maintenance = "MAINTENANCE";
}

public static class ContractStatuses
{
    public const string Draft = "DRAFT";
    public const string Active = "ACTIVE";
    public const string Ended = "ENDED";
}

public static class InvoiceStatuses
{
    public const string Draft = "DRAFT";
    public const string Issued = "ISSUED";
    public const string PartiallyPaid = "PARTIALLY_PAID";
    public const string Paid = "PAID";
    public const string Overdue = "OVERDUE";
}

public static class TicketStatuses
{
    public const string Open = "OPEN";
    public const string InProgress = "IN_PROGRESS";
    public const string Resolved = "RESOLVED";
    public const string Cancelled = "CANCELLED";
}

public static class OrderStatuses
{
    public const string Pending = "PENDING";
    public const string Completed = "COMPLETED";
    public const string Cancelled = "CANCELLED";
}

