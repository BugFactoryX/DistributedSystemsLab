namespace DistributedSystemsLab.Messaging;

internal sealed class OutboxRelay<TDatabase, TMessage>(
    OutboxStore<TDatabase, TMessage> store, IOptions<BrokerOptions> broker, MessagingOwner owner,
    ILogger<OutboxRelay<TDatabase, TMessage>> logger) : BackgroundService
    where TDatabase : DbContext where TMessage : OutboundMessage
{
    private const int MaximumUnroutableAttempts = 6;
    private static readonly TimeSpan _idle = TimeSpan.FromMilliseconds(350);
    private static readonly TimeSpan _publishBudget = TimeSpan.FromSeconds(6);
    private bool _faultInjected;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var attempt = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var connection = await broker.Value.ConnectAsync(owner.Service, stoppingToken);
                var confirmations = new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true);
                await using var channel = await connection.CreateChannelAsync(confirmations, stoppingToken);
                while (channel.IsOpen && !stoppingToken.IsCancellationRequested)
                {
                    TMessage? message;
                    try
                    {
                        message = await store.ClaimAsync(stoppingToken);
                    }
                    catch (Exception error) when (MessagePersistence.IsDatabaseFailure(error))
                    {
                        MessagingTelemetry.Record(logger, "relay", Guid.Empty, Guid.Empty, "store-unavailable");
                        await Task.Delay(MessagingRetry.Delay(++attempt), stoppingToken);
                        continue;
                    }

                    if (message is null)
                    {
                        attempt = 0;
                        await Task.Delay(_idle, stoppingToken);
                        continue;
                    }

                    if (InjectOnce(MessagingFault.HoldRelayClaim, message.OrderId))
                    {
                        MessagingTelemetry.Record(logger, "relay", message.Id, message.OrderId, "holding-claim");
                        using var wait = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                        wait.CancelAfter(TimeSpan.FromSeconds(75));
                        try
                        {
                            await store.WaitForPeerAsync(broker.Value.PeerOrderId, wait.Token);
                        }
                        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                        {
                            await RecordFailureAsync(message, "fixture-wait-elapsed", terminal: false, stoppingToken);
                            continue;
                        }
                    }

                    await PublishAsync(connection, channel, message, stoppingToken);
                    attempt = 0;
                }
            }
            catch (Exception error) when (MessagingRetry.IsTransportFailure(error) || MessagePersistence.IsDatabaseFailure(error))
            {
                MessagingTelemetry.Record(logger, "relay", Guid.Empty, Guid.Empty, "dependency-unavailable");
                await Task.Delay(MessagingRetry.Delay(++attempt), stoppingToken);
            }
        }
    }

    private async Task PublishAsync(IConnection connection, IChannel channel, TMessage message, CancellationToken cancellationToken)
    {
        var route = MessageRoutes.ByName(message.MessageType);
        if (route is null || route.Producer != owner.Service || message.SchemaVersion != 1)
        {
            await RecordFailureAsync(message, "unsupported-contract", terminal: true, cancellationToken);
            return;
        }

        MessageEnvelope envelope;
        try
        {
            envelope = MessageEnvelope.Create(message, route);
            if (broker.Value.MatchesFault(MessagingFault.OversizedTraceState, message.OrderId))
            {
                envelope = envelope with { TraceState = "probe=" + new string('x', 520) };
            }
        }
        catch (JsonException)
        {
            await RecordFailureAsync(message, "invalid-outbox-data", terminal: true, cancellationToken);
            return;
        }

        using var activity = StartProducer(envelope);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_publishBudget);
        var properties = new BasicProperties
        {
            DeliveryMode = DeliveryModes.Persistent,
            ContentType = MessageEnvelope.ContentType,
            MessageId = envelope.Id.ToString("D"),
            CorrelationId = envelope.CorrelationId.ToString("D"),
            Type = envelope.Type
        };
        var unroutable = InjectOnce(MessagingFault.UnroutableFirstPublish, envelope.Subject);
        var routingKey = unroutable ? route.Type + ".unbound" : route.Type;
        var body = broker.Value.MatchesFault(MessagingFault.MalformedCommand, envelope.Subject)
            ? "{"u8.ToArray()
            : JsonSerializer.SerializeToUtf8Bytes(envelope, MessageEnvelope.JsonOptions);
        try
        {
            if (InjectOnce(MessagingFault.PublisherConfirmationUnobserved, envelope.Subject))
            {
                var sendOnly = new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: false);
                await using var unobserved = await connection.CreateChannelAsync(sendOnly, deadline.Token);
                await unobserved.BasicPublishAsync(MessageRoutes.Exchange(owner.Service), routingKey, mandatory: true,
                    properties, body, deadline.Token);
                await RecordFailureAsync(message, "confirm-uncertain", terminal: false, cancellationToken);
                return;
            }

            await channel.BasicPublishAsync(MessageRoutes.Exchange(owner.Service), routingKey, mandatory: true,
                properties, body, deadline.Token);
            if (broker.Value.MatchesFault(MessagingFault.PublisherExitBeforeRecordingConfirmation, envelope.Subject))
            {
                Environment.Exit(73);
            }
        }
        catch (PublishException error)
        {
            await RecordFailureAsync(message, error.IsReturn ? "unroutable" : "broker-nack",
                terminal: error.IsReturn && message.Attempts >= MaximumUnroutableAttempts, cancellationToken);
            return;
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested &&
            (MessagingRetry.IsTransportFailure(error) || error is OperationCanceledException))
        {
            await RecordFailureAsync(message, "confirm-uncertain", terminal: false, cancellationToken);
            return;
        }

        var marked = await store.PublishedAsync(message, cancellationToken);
        MessagingTelemetry.Record(logger, "publish", message.Id, message.OrderId, marked ? "confirmed" : "lease-expired");
    }

    private async Task RecordFailureAsync(TMessage message, string failure, bool terminal, CancellationToken cancellationToken)
    {
        await store.RetryAsync(message, failure, terminal, cancellationToken);
        MessagingTelemetry.Record(logger, "publish", message.Id, message.OrderId, failure);
    }

    private bool InjectOnce(MessagingFault fault, Guid orderId)
    {
        if (_faultInjected || !broker.Value.MatchesFault(fault, orderId))
        {
            return false;
        }

        _faultInjected = true;
        return true;
    }

    private static Activity? StartProducer(MessageEnvelope message)
    {
        return ActivityContext.TryParse(message.TraceParent, message.TraceState, isRemote: false, out var parent)
            ? MessagingTelemetry.Source.StartActivity("rabbitmq.publish", ActivityKind.Producer, parent)
            : MessagingTelemetry.Source.StartActivity("rabbitmq.publish", ActivityKind.Producer);
    }
}
