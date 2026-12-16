namespace DistributedSystemsLab.Messaging.RabbitMq;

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
