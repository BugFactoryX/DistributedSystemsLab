namespace DistributedSystemsLab.Payments.Hosting;

internal static class ServiceTelemetry
{
    public const string ServiceName = "DistributedSystemsLab.Payments";
    private static readonly Meter _meter = new(ServiceName);
    private static readonly Counter<long> _operations = _meter.CreateCounter<long>("lab.payments.operations");
    public static ActivitySource Source { get; } = new(ServiceName);

    public static void Record(Activity? activity, string outcome)
    {
        activity?.SetTag("lab.operation.outcome", outcome);
        _operations.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
    }
}
