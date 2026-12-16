namespace DistributedSystemsLab.Inventory.Hosting;

internal static class ServiceTelemetry
{
    public const string ServiceName = "DistributedSystemsLab.Inventory";
    private static readonly Meter _meter = new(ServiceName);
    private static readonly Counter<long> _operations = _meter.CreateCounter<long>("lab.inventory.operations");
    public static ActivitySource Source { get; } = new(ServiceName);

    public static void Record(Activity? activity, string outcome)
    {
        activity?.SetTag("lab.operation.outcome", outcome);
        _operations.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
    }
}
