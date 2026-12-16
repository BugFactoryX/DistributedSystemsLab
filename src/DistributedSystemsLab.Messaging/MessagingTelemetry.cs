namespace DistributedSystemsLab.Messaging;

public static partial class MessagingTelemetry
{
    public const string Name = "DistributedSystemsLab.Messaging";
    internal static ActivitySource Source { get; } = new(Name);
    private static readonly Meter _meter = new(Name);
    private static readonly Counter<long> _work = _meter.CreateCounter<long>("lab.messaging.operations");

    internal static void Record(ILogger logger, string kind, Guid id, Guid correlation, string outcome)
    {
        _work.Add(1, new KeyValuePair<string, object?>("operation", kind), new KeyValuePair<string, object?>("outcome", outcome));
        Log(logger, kind, id, correlation, outcome);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Messaging {Operation} {MessageId} order {CorrelationId} returned {Outcome}")]
    private static partial void Log(ILogger logger, string operation, Guid messageId, Guid correlationId, string outcome);
}
