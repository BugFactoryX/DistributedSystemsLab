namespace DistributedSystemsLab.Messaging;

internal sealed class InboxConsumer<TDatabase>(
    InboxProcessor<TDatabase> inbox, IOptions<BrokerOptions> broker, MessagingOwner owner,
    ILogger<InboxConsumer<TDatabase>> logger) : BackgroundService where TDatabase : DbContext
{
    private const int MaximumBodyBytes = 64 * 1024;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var attempt = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var connection = await broker.Value.ConnectAsync(owner.Service, stoppingToken);
                await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
                await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 2, global: false, stoppingToken);
                var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                channel.ChannelShutdownAsync += (_, _) =>
                {
                    ended.TrySetResult();
                    return Task.CompletedTask;
                };
                channel.CallbackExceptionAsync += (_, _) =>
                {
                    MessagingTelemetry.Record(logger, "consumer", Guid.Empty, Guid.Empty, "callback-failed");
                    ended.TrySetResult();
                    return Task.CompletedTask;
                };
                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.UnregisteredAsync += (_, _) =>
                {
                    ended.TrySetResult();
                    return Task.CompletedTask;
                };
                consumer.ReceivedAsync += (_, delivery) => ReceiveAsync(channel, delivery, stoppingToken);
                await channel.BasicConsumeAsync(MessageRoutes.Queue(owner.Service), autoAck: false, consumer, stoppingToken);
                attempt = 0;
                await ended.Task.WaitAsync(stoppingToken);
            }
            catch (Exception error) when (MessagingRetry.IsTransportFailure(error))
            {
                MessagingTelemetry.Record(logger, "consumer", Guid.Empty, Guid.Empty, "broker-unavailable");
            }

            await Task.Delay(MessagingRetry.Delay(++attempt), stoppingToken);
        }
    }

    private async Task ReceiveAsync(IChannel channel, BasicDeliverEventArgs delivery, CancellationToken stoppingToken)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, delivery.CancellationToken);
        var cancellation = request.Token;
        MessageEnvelope? envelope = null;
        try
        {
            var decoded = Decode(delivery, owner.Service);
            envelope = decoded with { TraceState = MessageEnvelope.FilterTraceState(decoded.TraceState) };
            var route = MessageRoutes.ByType(envelope.Type) ?? throw new InvalidMessageException("Unknown routing type.");
            ActivityContext.TryParse(envelope.TraceParent, envelope.TraceState, isRemote: true, out var parent);
            using var activity = MessagingTelemetry.Source.StartActivity("rabbitmq.process", ActivityKind.Consumer, parent);
            await inbox.WaitIfScheduledAsync(envelope.Id, cancellation);
            var outcome = await inbox.ProcessAsync(route, envelope, cancellation);
            MessagingTelemetry.Record(logger, "consume", envelope.Id, envelope.CorrelationId, outcome.ToString());
            if (outcome == InboxOutcome.Applied && broker.Value.MatchesFault(MessagingFault.ConsumerExitAfterCommit, envelope.Subject))
            {
                Environment.Exit(72);
            }

            if (outcome == InboxOutcome.ConflictingIdentity)
            {
                await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, cancellation);
                return;
            }

            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, cancellation);
        }
        catch (Exception error) when (error is JsonException or InvalidMessageException)
        {
            MessagingTelemetry.Record(logger, "consume", envelope?.Id ?? Guid.Empty, envelope?.CorrelationId ?? Guid.Empty, "invalid-message");
            await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, cancellation);
        }
        catch (Exception error) when (envelope is not null && MessagePersistence.IsDatabaseFailure(error))
        {
            var count = delivery.BasicProperties.Headers is { } headers && headers.TryGetValue("x-delivery-count", out var value)
                ? value : null;
            var failures = count is long longCount ? (int)Math.Clamp(longCount, 0, 30)
                : count is int intCount ? Math.Clamp(intCount, 0, 30) : 0;
            var delay = MessagingRetry.Delay(failures + 1);
            MessagingTelemetry.Record(logger, "consume", envelope.Id, envelope.CorrelationId, "store-unavailable");
            try
            {
                await inbox.ScheduleAsync(envelope.Id, delay, cancellation);
            }
            catch (Exception scheduleError) when (MessagePersistence.IsDatabaseFailure(scheduleError))
            {
                // RabbitMQ's durable deferred delivery and delivery limit remain active during a database outage.
                await Task.Delay(delay, cancellation);
            }

            await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: true, cancellation);
        }
    }

    private static MessageEnvelope Decode(BasicDeliverEventArgs delivery, LabService recipient)
    {
        if (delivery.Body.IsEmpty || delivery.Body.Length > MaximumBodyBytes ||
            delivery.BasicProperties.ContentType != MessageEnvelope.ContentType)
        {
            throw new InvalidMessageException("The delivery is not a supported CloudEvent.");
        }

        var envelope = JsonSerializer.Deserialize<MessageEnvelope>(delivery.Body.Span, MessageEnvelope.JsonOptions);
        var route = envelope is null ? null : MessageRoutes.ByType(envelope.Type);
        if (envelope is null || route is null || route.Recipient != recipient || route.Type != delivery.RoutingKey ||
            MessageRoutes.Exchange(route.Producer) != delivery.Exchange || MessageRoutes.Source(route.Producer) != envelope.Source ||
            envelope.SpecVersion != "1.0" || envelope.DataContentType != "application/json" || envelope.Id == Guid.Empty ||
            envelope.CorrelationId != envelope.Subject || envelope.Subject == Guid.Empty || envelope.Time == default ||
            envelope.Id.ToString("D") != delivery.BasicProperties.MessageId ||
            envelope.CorrelationId.ToString("D") != delivery.BasicProperties.CorrelationId ||
            envelope.Type != delivery.BasicProperties.Type)
        {
            throw new InvalidMessageException("The wire identity or destination is invalid.");
        }

        return envelope;
    }
}
