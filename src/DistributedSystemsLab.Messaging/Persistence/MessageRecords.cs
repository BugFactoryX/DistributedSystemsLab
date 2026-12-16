namespace DistributedSystemsLab.Messaging;

public abstract class OutboundMessage
{
    protected OutboundMessage()
    {
    }

    protected OutboundMessage(Guid orderId, string messageType, DateTimeOffset occurredAt, string payload, Guid? causationId = null)
    {
        Id = Guid.NewGuid();
        OrderId = orderId;
        MessageType = messageType;
        SchemaVersion = 1;
        OccurredAt = occurredAt;
        Payload = payload;
        CausationId = causationId;
        var activity = Activity.Current;
        TraceParent = activity?.IdFormat == ActivityIdFormat.W3C ? activity.Id : null;
        TraceState = MessageEnvelope.FilterTraceState(activity?.TraceStateString);
    }

    protected OutboundMessage(string type, IOperationMessage data, DateTimeOffset now, Guid? causationId)
        : this(data.OrderId, type, now, JsonSerializer.Serialize(data, data.GetType(), MessageEnvelope.JsonOptions), causationId)
    {
    }

    public Guid Id { get; private set; }
    public Guid OrderId { get; private set; }
    public string MessageType { get; private set; } = string.Empty;
    public int SchemaVersion { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }
    public string Payload { get; private set; } = string.Empty;
    public Guid? CausationId { get; private set; }
    public string? TraceParent { get; private set; }
    public string? TraceState { get; private set; }
    public Guid? LeaseId { get; private set; }
    public DateTimeOffset? LeaseUntil { get; private set; }
    public int Attempts { get; private set; }
    public DateTimeOffset? NextAttemptAt { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }
    public DateTimeOffset? FailedAt { get; private set; }
    public string? LastFailure { get; private set; }

    internal void Claim(Guid lease, DateTimeOffset expires)
    {
        LeaseId = lease;
        LeaseUntil = expires;
        Attempts++;
    }
}

public sealed class ServiceOutbox : OutboundMessage
{
    private ServiceOutbox()
    {
    }

    public ServiceOutbox(string type, IOperationMessage data, MessageEnvelope cause, DateTimeOffset now)
        : base(type, data, now, cause.Id)
    {
    }
}

public sealed class InboxMessage
{
    public Guid Id { get; private set; }
    public Guid OrderId { get; private set; }
    public Guid OperationId { get; private set; }
    public string MessageType { get; private set; } = string.Empty;
    public string Envelope { get; private set; } = string.Empty;
    public DateTimeOffset ProcessedAt { get; private set; }
}

internal sealed class InboxRetry
{
    public Guid Id { get; private set; }
    public DateTimeOffset NextAttemptAt { get; private set; }
}
