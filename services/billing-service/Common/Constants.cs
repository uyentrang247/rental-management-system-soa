namespace RentalManagement.Services.Billing.Common
{

    public static class UserRoles
    {
        public const string Admin = "ADMIN";
        public const string Landlord = "LANDLORD";
        public const string Tenant = "TENANT";
    }

    public static class InvoiceStatuses
    {
        public const string Issued = "ISSUED";
        public const string PartiallyPaid = "PARTIALLY_PAID";
        public const string Paid = "PAID";
    }

    public static class PaymentMethods
    {
        public const string VietQr = "VIETQR";
        public const string Cash = "CASH";
    }
}