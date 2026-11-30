using Microsoft.Extensions.Options;
using PricePulse.Core.Monitoring;

namespace PricePulse.Web.Services;

public class PriceMonitorWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptions<PriceMonitorOptions> _options;
    private readonly ILogger<PriceMonitorWorker> _logger;

    public PriceMonitorWorker(
        IServiceScopeFactory scopeFactory,
        IOptions<PriceMonitorOptions> options,
        ILogger<PriceMonitorWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("PriceMonitorWorker starting with check interval {IntervalMinutes}m and poll rate {PollSeconds}s",
            _options.Value.CheckIntervalMinutes, _options.Value.WorkerPollIntervalSeconds);

        var checkInterval = TimeSpan.FromMinutes(_options.Value.CheckIntervalMinutes);
        var pollDelay = TimeSpan.FromSeconds(Math.Max(1, _options.Value.WorkerPollIntervalSeconds));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var monitorService = scope.ServiceProvider.GetRequiredService<IPriceMonitorService>();

                var processedCount = await monitorService.CheckAllDueAsync(checkInterval, stoppingToken);
                if (processedCount > 0)
                {
                    _logger.LogInformation("PriceMonitorWorker checked {Count} due products", processedCount);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error in PriceMonitorWorker cycle");
            }

            try
            {
                await Task.Delay(pollDelay, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }

        _logger.LogInformation("PriceMonitorWorker stopped");
    }
}
