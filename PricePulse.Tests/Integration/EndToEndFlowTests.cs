using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PricePulse.Core.Bot;
using PricePulse.Core.Data;
using PricePulse.Core.Domain.Entities;
using PricePulse.Core.Domain.Enums;
using PricePulse.Core.Monitoring;
using PricePulse.Core.Scraping;

namespace PricePulse.Tests.Integration;

public class EndToEndFlowTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly PricePulseDbContext _dbContext;

    public EndToEndFlowTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<PricePulseDbContext>()
            .UseSqlite(_connection)
            .Options;

        _dbContext = new PricePulseDbContext(options);
        _dbContext.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _dbContext.Dispose();
        _connection.Dispose();
    }

    private sealed class DynamicMockScraper : IMarketplaceScraper
    {
        public MarketplaceType Marketplace => MarketplaceType.Wildberries;
        public ScrapedProductInfo CurrentProduct { get; set; } = new("Товар", 5000m, 6000m, true, null, "12345");

        public Task<ScrapedProductInfo> ScrapeAsync(string urlOrSku, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(CurrentProduct);
        }
    }

    [Fact]
    public async Task EndToEnd_TrackProduct_PriceDrops_TriggersAlertAndRecordsHistory()
    {
        // 1. Arrange User & Scraper
        var user = new User
        {
            Email = "e2e@pricepulse.dev",
            TelegramChatId = 987654321
        };
        _dbContext.Users.Add(user);
        await _dbContext.SaveChangesAsync();

        var scraper = new DynamicMockScraper
        {
            CurrentProduct = new ScrapedProductInfo(
                Title: "Робот-пылесос Roborock",
                CurrentPrice: 35000m,
                OriginalPrice: 42000m,
                InStock: true,
                ImageUrl: "https://example.com/robot.jpg",
                Sku: "554433"
            )
        };
        var scraperFactory = new ScraperFactory([scraper]);
        var alertChannel = new PriceAlertChannel();
        var ruleEvaluator = new RuleEvaluator();
        var monitorService = new PriceMonitorService(_dbContext, scraperFactory, ruleEvaluator, alertChannel);

        // 2. Add product with initial snapshot and notification rule
        var item = new TrackedItem
        {
            UserId = user.Id,
            Title = scraper.CurrentProduct.Title,
            Url = "https://www.wildberries.ru/catalog/554433/detail.aspx",
            CanonicalUrl = "https://www.wildberries.ru/catalog/554433/detail.aspx",
            Marketplace = MarketplaceType.Wildberries,
            Sku = "554433",
            ImageUrl = scraper.CurrentProduct.ImageUrl,
            CurrentPrice = scraper.CurrentProduct.CurrentPrice,
            OriginalPrice = scraper.CurrentProduct.OriginalPrice,
            InStock = scraper.CurrentProduct.InStock,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
            LastCheckedAt = DateTimeOffset.UtcNow
        };

        item.Snapshots.Add(new PriceSnapshot
        {
            TrackedItemId = item.Id,
            Price = scraper.CurrentProduct.CurrentPrice,
            OriginalPrice = scraper.CurrentProduct.OriginalPrice,
            InStock = scraper.CurrentProduct.InStock,
            RecordedAt = DateTimeOffset.UtcNow.AddHours(-3)
        });

        item.NotificationRules.Add(new NotificationRule
        {
            TrackedItemId = item.Id,
            TargetPrice = 30000m,
            PercentDropThreshold = 10m,
            NotifyOnInStock = true,
            IsActive = true
        });

        _dbContext.TrackedItems.Add(item);
        await _dbContext.SaveChangesAsync();

        // 3. First check with unchanged price: snapshot deduplication works
        var updatedUnchanged = await monitorService.CheckProductAsync(item.Id);
        updatedUnchanged.Should().BeFalse();
        (await _dbContext.PriceSnapshots.CountAsync(s => s.TrackedItemId == item.Id)).Should().Be(1);
        alertChannel.Reader.TryRead(out _).Should().BeFalse();

        // 4. Price drops below target price (from 35000 to 29000)
        scraper.CurrentProduct = scraper.CurrentProduct with
        {
            CurrentPrice = 29000m
        };

        var updatedPriceDrop = await monitorService.CheckProductAsync(item.Id);
        updatedPriceDrop.Should().BeTrue();

        // Verify DB updated
        (await _dbContext.PriceSnapshots.CountAsync(s => s.TrackedItemId == item.Id)).Should().Be(2);
        var refreshedItem = await _dbContext.TrackedItems.FindAsync(item.Id);
        refreshedItem!.CurrentPrice.Should().Be(29000m);

        // 5. Verify alert event published
        alertChannel.Reader.TryRead(out var alertEvent).Should().BeTrue();
        alertEvent.Should().NotBeNull();
        alertEvent!.NewPrice.Should().Be(29000m);
        alertEvent.PreviousPrice.Should().Be(35000m);
        alertEvent.UserId.Should().Be(user.Id);

        // 6. Format notification message
        var message = MessageFormatter.FormatAlert(alertEvent);
        message.Should().Contain("Робот-пылесос Roborock");
        message.Should().Contain("29 000 ₽");
        message.Should().Contain("35 000 ₽");

        // 7. Record alert history in DB
        var history = new AlertHistory
        {
            TrackedItemId = alertEvent.TrackedItemId,
            UserId = alertEvent.UserId,
            TriggeredPrice = alertEvent.NewPrice,
            Message = alertEvent.TriggerReason,
            Channel = "Telegram",
            IsSuccessful = true,
            SentAt = DateTimeOffset.UtcNow
        };
        _dbContext.AlertHistories.Add(history);
        await _dbContext.SaveChangesAsync();

        (await _dbContext.AlertHistories.CountAsync()).Should().Be(1);
    }
}
