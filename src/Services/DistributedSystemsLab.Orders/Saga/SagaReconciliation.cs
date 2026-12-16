namespace DistributedSystemsLab.Orders.Saga;

internal sealed partial class SagaReconciliation(
    OrderCoordinator coordinator, TimeProvider clock, ILogger<SagaReconciliation> logger) : BackgroundService
{
    private static readonly TimeSpan _scanInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan _databaseRetry = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = _scanInterval;
            try
            {
                await coordinator.ReconcileDueAsync(stoppingToken);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested && MessagePersistence.IsDatabaseFailure(error))
            {
                DatabaseUnavailable(logger, error.GetType().Name);
                delay = _databaseRetry;
            }

            await Task.Delay(delay, clock, stoppingToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Saga reconciliation will retry after database failure {ErrorType}")]
    private static partial void DatabaseUnavailable(ILogger logger, string errorType);
}
