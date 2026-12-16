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
