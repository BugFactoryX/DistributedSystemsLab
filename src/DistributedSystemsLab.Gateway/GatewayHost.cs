namespace DistributedSystemsLab.Gateway;

internal static class GatewayHost
{
    private const string OrdersCluster = "orders";
    private static readonly TimeSpan _upstreamTimeout = TimeSpan.FromSeconds(10);

    public static void Configure(WebApplicationBuilder builder)
    {
        builder.Services.AddOptions<GatewayOptions>().BindConfiguration(GatewayOptions.SectionName)
            .Validate(options => options.IsValid(), "Gateway requires the HTTPS Orders origin.")
            .ValidateOnStart();
        var orders = builder.Configuration.GetSection(GatewayOptions.SectionName).Get<GatewayOptions>();
        if (orders is not { OrdersAddress: { } address } || !orders.IsValid())
        {
            throw new InvalidOperationException("The HTTPS Orders origin must be configured.");
        }

        builder.Services.AddLabBearer(LabBearer.OrdersAudience, LabBearer.ReadOrders, LabBearer.WriteOrders);
        builder.Services.AddProblemDetails();
        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService("DistributedSystemsLab.Gateway"))
            .WithTracing(tracing => tracing.AddAspNetCoreInstrumentation().AddSource("Yarp.ReverseProxy"))
            .WithMetrics(metrics => metrics.AddAspNetCoreInstrumentation());
        builder.Services.AddHealthChecks().AddCheck<OrdersHealth>("orders", timeout: TimeSpan.FromSeconds(3));

        RouteConfig[] routes =
        [
            Route("place-order", "/api/v1/orders", "POST", LabBearer.WriteOrders),
            Route("get-order", "/api/v1/orders/{orderId:guid}", "GET", LabBearer.ReadOrders),
            Route("cancel-order", "/api/v1/orders/{orderId:guid}/cancel", "POST", LabBearer.WriteOrders),
            Route("order-events", "/api/v1/orders/{orderId:guid}/events", "GET", LabBearer.ReadOrders),
            Route("catalog", "/api/v1/catalog", "GET", LabBearer.ReadOrders),
            Route("availability", "/api/v1/catalog/{sku}/availability", "GET", LabBearer.ReadOrders),
            Route("openapi", "/openapi/v1.json", "GET", LabBearer.ReadOrders)
        ];

        builder.Services.AddReverseProxy().LoadFromMemory(routes,
        [
            new ClusterConfig
            {
                ClusterId = OrdersCluster,
                Destinations = new Dictionary<string, DestinationConfig>
                {
                    [OrdersCluster] = new() { Address = address.AbsoluteUri }
                },
                HttpRequest = new() { ActivityTimeout = _upstreamTimeout },
                HealthCheck = new HealthCheckConfig
                {
                    Active = new ActiveHealthCheckConfig
                    {
                        Enabled = true,
                        Interval = TimeSpan.FromSeconds(5),
                        Timeout = TimeSpan.FromSeconds(3),
                        Policy = "ConsecutiveFailures",
                        Path = "/health/ready"
                    }
                }
            }
        ]);
        builder.Services.AddHttpClient(nameof(OrdersHealth), client => client.BaseAddress = address)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                UseProxy = false,
                AllowAutoRedirect = false
            });
    }

    private static RouteConfig Route(string id, string path, string method, string policy)
    {
        return new RouteConfig
        {
            RouteId = id,
            ClusterId = OrdersCluster,
            AuthorizationPolicy = policy,
            Match = new RouteMatch { Path = path, Methods = [method] }
        };
    }
}
