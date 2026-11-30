using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PricePulse.Core.Bot;
using PricePulse.Core.Monitoring;
using PricePulse.Web.Services;

namespace PricePulse.Tests.Bot;

public class TelegramBotWorkerTests
{
    [Fact]
    public async Task TelegramBotWorker_WhenTokenEmpty_StartsAndStopsGracefullyWithoutCrashing()
    {
        var services = new ServiceCollection();
        var sp = services.BuildServiceProvider();
        var scopeFactory = sp.GetRequiredService<IServiceScopeFactory>();

        var options = Options.Create(new TelegramBotOptions
        {
            BotToken = "",
            Enabled = true
        });

        var worker = new TelegramBotWorker(scopeFactory, options, NullLogger<TelegramBotWorker>.Instance);

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        await worker.StartAsync(cts.Token);
        await Task.Delay(60);
        await worker.StopAsync(CancellationToken.None);

        worker.ExecuteTask.Should().NotBeNull();
    }

    [Fact]
    public async Task TelegramNotificationConsumer_WhenTokenEmpty_ConsumesChannelWithoutCrashing()
    {
        var channel = new PriceAlertChannel();
        var services = new ServiceCollection();
        var sp = services.BuildServiceProvider();
        var scopeFactory = sp.GetRequiredService<IServiceScopeFactory>();

        var options = Options.Create(new TelegramBotOptions
        {
            BotToken = null,
            Enabled = false
        });

        var consumer = new TelegramNotificationConsumer(channel, scopeFactory, options, NullLogger<TelegramNotificationConsumer>.Instance);

        await channel.PublishAsync(new PriceAlertEvent(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Тестовый товар",
            "https://ozon.ru/product/123",
            1000m,
            800m,
            1200m,
            true,
            "Скидка"
        ));

        using var cts = new CancellationTokenSource();
        await consumer.StartAsync(cts.Token);

        for (var i = 0; i < 20; i++)
        {
            if (channel.Reader.Count == 0)
            {
                break;
            }
            await Task.Delay(25);
        }

        await consumer.StopAsync(CancellationToken.None);

        channel.Reader.TryRead(out _).Should().BeFalse();
    }
}
