using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PricePulse.Core.Monitoring;
using PricePulse.Web.Services;

namespace PricePulse.Tests.Monitoring;

public class PriceMonitorWorkerTests
{
    private sealed class FakeMonitorService : IPriceMonitorService
    {
        public int CallCount { get; private set; }

        public Task<bool> CheckProductAsync(Guid trackedItemId, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(true);
        }

        public Task<int> CheckAllDueAsync(TimeSpan interval, CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(1);
        }
    }

    [Fact]
    public async Task PriceMonitorWorker_ExecutesCycleAndStopsGracefully()
    {
        var services = new ServiceCollection();
        var fakeMonitor = new FakeMonitorService();
        services.AddScoped<IPriceMonitorService>(_ => fakeMonitor);

        var serviceProvider = services.BuildServiceProvider();
        var scopeFactory = serviceProvider.GetRequiredService<IServiceScopeFactory>();

        var options = Options.Create(new PriceMonitorOptions
        {
            CheckIntervalMinutes = 1,
            WorkerPollIntervalSeconds = 1
        });

        var worker = new PriceMonitorWorker(scopeFactory, options, NullLogger<PriceMonitorWorker>.Instance);

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        await worker.StartAsync(cts.Token);
        await Task.Delay(100);
        await worker.StopAsync(CancellationToken.None);

        fakeMonitor.CallCount.Should().BeGreaterThan(0);
    }
}
