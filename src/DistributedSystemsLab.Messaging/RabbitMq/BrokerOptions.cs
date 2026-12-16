namespace DistributedSystemsLab.Messaging.RabbitMq;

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
