namespace DistributedSystemsLab.Orders.Http;

internal static class OrdersEndpoints
{
    internal const string AvailabilityAdmission = "inventory-availability";
    private const string IdempotencyKey = "Idempotency-Key";
    private const string OrderLocationPrefix = "/api/v1/orders/";

    public static void Map(WebApplication app)
    {
        var v1 = app.MapGroup("/api/v1");
        v1.MapPost("/orders", CreateAsync).RequireAuthorization(LabBearer.WriteOrders)
            .WithName("PlaceOrderV1").Produces<OrderReceipt>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest).ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        v1.MapGet("/orders/{orderId:guid}", GetAsync).RequireAuthorization(LabBearer.ReadOrders)
            .WithName("GetOrderV1").Produces<OrderView>().ProducesProblem(StatusCodes.Status404NotFound);
        v1.MapPost("/orders/{orderId:guid}/cancel", CancelAsync).RequireAuthorization(LabBearer.WriteOrders)
            .WithName("CancelOrderV1").Produces(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        v1.MapGet("/orders/{orderId:guid}/events", EventsAsync).RequireAuthorization(LabBearer.ReadOrders)
            .WithName("GetOrderEventsV1").Produces<OrderEventView[]>().ProducesProblem(StatusCodes.Status404NotFound);
        v1.MapGet("/catalog", CatalogAsync).RequireAuthorization(LabBearer.ReadOrders)
            .WithName("ListCatalogV1").Produces<OfferView[]>();
        v1.MapGet("/catalog/{sku}/availability", AvailabilityAsync).RequireAuthorization(LabBearer.ReadOrders)
            .RequireRateLimiting(AvailabilityAdmission)
            .WithName("GetAvailabilityV1").Produces<AvailabilityView>()
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status502BadGateway)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .ProducesProblem(StatusCodes.Status504GatewayTimeout);
        app.MapOpenApi().RequireAuthorization(LabBearer.ReadOrders);
    }

    private static async Task<IResult> CreateAsync(
        CreateOrderInput input, [FromHeader(Name = IdempotencyKey)] string idempotencyKey, HttpContext context,
        OrderPlacement placement, CancellationToken cancellationToken)
    {
        var keys = context.Request.Headers[IdempotencyKey];
        var caller = LabBearer.SubjectKey(context.User);
        if (caller is null)
        {
            return Results.Unauthorized();
        }

        if (keys.Count != 1 || string.IsNullOrWhiteSpace(idempotencyKey) || input.Items is null ||
            input.Items.Any(item => item is null))
        {
            return Problem(StatusCodes.Status400BadRequest, "Send one idempotency key and valid order items.");
        }

        var request = new OrderRequest(caller, idempotencyKey, [.. input.Items.Select(item => new OrderItemRequest(item.Sku, item.Quantity))]);
        var result = await placement.AcceptAsync(request, cancellationToken);
        return result.Outcome switch
        {
            OrderOutcome.Accepted when result.Receipt is { } receipt =>
                Results.Accepted(OrderLocationPrefix + receipt.OrderId.ToString("D"), receipt),
            OrderOutcome.Conflict => Problem(StatusCodes.Status409Conflict, "The idempotency key already belongs to different order details."),
            OrderOutcome.InvalidRequest => Problem(StatusCodes.Status400BadRequest, "The order details are invalid."),
            _ => Problem(StatusCodes.Status422UnprocessableEntity, "The selected offers cannot be used for checkout.")
        };
    }

    private static async Task<IResult> GetAsync(
        Guid orderId, ClaimsPrincipal caller, OrdersQueries queries, CancellationToken cancellationToken)
    {
        var order = await queries.FindAsync(orderId, LabBearer.SubjectKey(caller), cancellationToken);
        return order is null ? MissingOrder() : Results.Ok(order);
    }

    private static async Task<IResult> EventsAsync(
        Guid orderId, ClaimsPrincipal caller, OrdersQueries queries, CancellationToken cancellationToken)
    {
        var events = await queries.FindEventsAsync(orderId, LabBearer.SubjectKey(caller), cancellationToken);
        return events is null ? MissingOrder() : Results.Ok(events);
    }

    private static async Task<IResult> CancelAsync(
        Guid orderId, ClaimsPrincipal principal, OrderCoordinator coordinator, CancellationToken cancellationToken)
    {
        var caller = LabBearer.SubjectKey(principal);
        if (caller is null)
        {
            return Results.Unauthorized();
        }

        var outcome = await coordinator.CancelAsync(orderId, caller, cancellationToken);
        return outcome switch
        {
            CancellationOutcome.Accepted => Results.Accepted(OrderLocationPrefix + orderId.ToString("D")),
            CancellationOutcome.AlreadyConfirmed => Problem(StatusCodes.Status409Conflict, "The confirmed order cannot be cancelled."),
            _ => MissingOrder()
        };
    }

    private static async Task<IResult> CatalogAsync(OrdersQueries queries, CancellationToken cancellationToken)
    {
        return Results.Ok(await queries.OffersAsync(cancellationToken));
    }

    private static async Task<IResult> AvailabilityAsync(
        string sku, OrdersQueries queries, InventoryClient inventory, CancellationToken cancellationToken)
    {
        if (sku.Length > OrderOffer.MaximumSkuLength || !await queries.HasOfferAsync(sku, cancellationToken))
        {
            return Problem(StatusCodes.Status404NotFound, "The offer is unknown.");
        }

        var availability = await inventory.ReadAsync(sku, cancellationToken);
        return availability.Outcome switch
        {
            AvailabilityOutcome.Found when availability.AvailableQuantity is { } quantity =>
                Results.Ok(new AvailabilityView(sku, quantity)),
            AvailabilityOutcome.NotFound => Problem(StatusCodes.Status404NotFound, "Stock availability is unknown."),
            AvailabilityOutcome.DeadlineExceeded => Problem(StatusCodes.Status504GatewayTimeout, "The inventory deadline expired."),
            _ => Problem(StatusCodes.Status502BadGateway, "Inventory availability is unavailable.")
        };
    }

    private static IResult MissingOrder()
    {
        return Problem(StatusCodes.Status404NotFound, "The order is unknown.");
    }

    private static IResult Problem(int status, string title)
    {
        return Results.Problem(statusCode: status, title: title);
    }

    internal sealed record CreateOrderInput(IReadOnlyList<CreateOrderItem> Items);
    internal sealed record CreateOrderItem(string Sku, int Quantity);
    internal sealed record AvailabilityView(string Sku, int AvailableQuantity);
}
