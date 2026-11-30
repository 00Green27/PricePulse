namespace PricePulse.Core.Monitoring;

public interface IPriceMonitorService
{
    Task<bool> CheckProductAsync(Guid trackedItemId, CancellationToken cancellationToken = default);
    Task<int> CheckAllDueAsync(TimeSpan interval, CancellationToken cancellationToken = default);
}
