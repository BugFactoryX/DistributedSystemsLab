namespace DistributedSystemsLab.Messaging;

public interface IMessageHandler<in TDatabase> where TDatabase : DbContext
{
    Task HandleAsync(TDatabase database, MessageRoute route, MessageEnvelope message, CancellationToken cancellationToken);
}

public static class MessagingRegistration
{
    public static void AddLabMessaging<TDatabase, TMessage, THandler>(this IServiceCollection services, LabService owner)
        where TDatabase : DbContext
        where TMessage : OutboundMessage
        where THandler : class, IMessageHandler<TDatabase>
    {
        services.AddOptions<BrokerOptions>().BindConfiguration(BrokerOptions.SectionName)
            .Validate(options => options.IsValid(), "The owned RabbitMQ host and lab credential are required.")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(new MessagingOwner(owner));
        services.AddScoped<IMessageHandler<TDatabase>, THandler>();
        services.AddSingleton<OutboxStore<TDatabase, TMessage>>();
        services.AddSingleton<InboxProcessor<TDatabase>>();
        services.AddHostedService<OutboxRelay<TDatabase, TMessage>>();
        services.AddHostedService<InboxConsumer<TDatabase>>();
    }
}

internal sealed record MessagingOwner(LabService Service);

internal enum MessagingFault
{
    None,
    ConsumerExitAfterCommit,
    PublisherExitBeforeRecordingConfirmation,
    PublisherConfirmationUnobserved,
    UnroutableFirstPublish,
    MalformedCommand,
    OversizedTraceState,
    HoldRelayClaim
}

internal sealed class BrokerOptions
{
    public const string SectionName = "Broker";

    public string Host { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string TestProject { get; set; } = string.Empty;
    public MessagingFault Fault { get; set; }
    public Guid FaultOrderId { get; set; }
    public Guid PeerOrderId { get; set; }

    public bool IsValid() => !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(Password) &&
        (Fault == MessagingFault.None ? FaultOrderId == Guid.Empty : Enum.IsDefined(Fault) && FaultOrderId != Guid.Empty &&
            Host == "rabbitmq" && TestProject.StartsWith("distributed-systems-lab-test-", StringComparison.Ordinal)) &&
        (Fault == MessagingFault.HoldRelayClaim ? PeerOrderId != Guid.Empty && PeerOrderId != FaultOrderId : PeerOrderId == Guid.Empty);

    public bool MatchesFault(MessagingFault fault, Guid orderId) => Fault == fault && FaultOrderId == orderId;

    public Task<IConnection> ConnectAsync(LabService service, CancellationToken cancellationToken)
    {
        var connection = new ConnectionFactory
        {
            HostName = Host,
            VirtualHost = "lab",
            UserName = MessageRoutes.ServiceName(service),
            Password = Password,
            AutomaticRecoveryEnabled = false,
            RequestedConnectionTimeout = TimeSpan.FromSeconds(5),
            ContinuationTimeout = TimeSpan.FromSeconds(5),
            RequestedHeartbeat = TimeSpan.FromSeconds(10)
        };
        return connection.CreateConnectionAsync(cancellationToken);
    }
}

internal static class MessagingRetry
{
    public static TimeSpan Delay(int attempt)
    {
        var interval = 250 * Math.Pow(2, Math.Clamp(attempt - 1, 0, 7));
        return TimeSpan.FromMilliseconds(Math.Min(30_000, interval + Random.Shared.NextDouble() * interval / 4));
    }

    public static bool IsTransportFailure(Exception error) =>
        error is BrokerUnreachableException or OperationInterruptedException or IOException or SocketException or TimeoutException;
}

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
