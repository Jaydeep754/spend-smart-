namespace SpendSmart.Services;

public sealed class RecurringTransactionProcessor : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<RecurringTransactionProcessor> _logger;

    public RecurringTransactionProcessor(IServiceScopeFactory scopeFactory, ILogger<RecurringTransactionProcessor> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Scheduled recurring background service started.");

        // Check and process due rules at application startup
        await ProcessDueTransactionsAsync(stoppingToken);

        // Schedule periodic check every 1 minute
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await ProcessDueTransactionsAsync(stoppingToken);
        }
    }

    private async Task ProcessDueTransactionsAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var recurringService = scope.ServiceProvider.GetRequiredService<IRecurringService>();
            var count = await recurringService.ProcessDueRulesAsync(cancellationToken);
            if (count > 0)
            {
                _logger.LogInformation("Scheduled background service processed {Count} due recurring rule(s).", count);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Scheduled background service failed to process due recurring transactions.");
        }
    }
}
