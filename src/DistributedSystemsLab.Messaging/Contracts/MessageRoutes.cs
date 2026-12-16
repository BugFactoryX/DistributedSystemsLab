namespace DistributedSystemsLab.Messaging;

public enum LabService
{
    Orders,
    Inventory,
    Payments
}

public sealed record MessageRoute(string Name, string Type, LabService Producer, LabService Recipient);

public static class MessageRoutes
{
    public const string ReserveStock = "ReserveStock";
    public const string StockReserved = "StockReserved";
    public const string StockRejected = "StockRejected";
    public const string AuthorizePayment = "AuthorizePayment";
    public const string PaymentAuthorized = "PaymentAuthorized";
    public const string PaymentDeclined = "PaymentDeclined";
    public const string CommitStock = "CommitStock";
    public const string StockCommitted = "StockCommitted";
    public const string StockCommitRejected = "StockCommitRejected";
    public const string CloseStock = "CloseStock";
    public const string StockClosed = "StockClosed";
    public const string ClosePayment = "ClosePayment";
    public const string PaymentClosed = "PaymentClosed";

    private static readonly MessageRoute[] _routes =
    [
        new(ReserveStock, "lab.inventory.reserve-stock.v1", LabService.Orders, LabService.Inventory),
        new(StockReserved, "lab.inventory.stock-reserved.v1", LabService.Inventory, LabService.Orders),
        new(StockRejected, "lab.inventory.stock-rejected.v1", LabService.Inventory, LabService.Orders),
        new(AuthorizePayment, "lab.payments.authorize-payment.v1", LabService.Orders, LabService.Payments),
        new(PaymentAuthorized, "lab.payments.payment-authorized.v1", LabService.Payments, LabService.Orders),
        new(PaymentDeclined, "lab.payments.payment-declined.v1", LabService.Payments, LabService.Orders),
        new(CommitStock, "lab.inventory.commit-stock.v1", LabService.Orders, LabService.Inventory),
        new(StockCommitted, "lab.inventory.stock-committed.v1", LabService.Inventory, LabService.Orders),
        new(StockCommitRejected, "lab.inventory.stock-commit-rejected.v1", LabService.Inventory, LabService.Orders),
        new(CloseStock, "lab.inventory.close-stock.v1", LabService.Orders, LabService.Inventory),
        new(StockClosed, "lab.inventory.stock-closed.v1", LabService.Inventory, LabService.Orders),
        new(ClosePayment, "lab.payments.close-payment.v1", LabService.Orders, LabService.Payments),
        new(PaymentClosed, "lab.payments.payment-closed.v1", LabService.Payments, LabService.Orders)
    ];

    public static string ServiceName(LabService service)
    {
        return service switch
        {
            LabService.Orders => "orders",
            LabService.Inventory => "inventory",
            LabService.Payments => "payments",
            _ => throw new ArgumentOutOfRangeException(nameof(service))
        };
    }

    public static string Exchange(LabService service) => $"lab.{ServiceName(service)}.out";
    public static string Queue(LabService service) => $"lab.{ServiceName(service)}.in";
    internal static string Source(LabService service) => $"urn:distributedsystemslab:{ServiceName(service)}";
    public static MessageRoute? ByName(string name) => _routes.FirstOrDefault(route => route.Name == name);
    public static MessageRoute? ByType(string type) => _routes.FirstOrDefault(route => route.Type == type);
}
