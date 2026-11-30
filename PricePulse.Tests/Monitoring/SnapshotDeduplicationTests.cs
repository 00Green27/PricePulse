using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PricePulse.Core.Data;
using PricePulse.Core.Domain.Entities;
using PricePulse.Core.Domain.Enums;
using PricePulse.Core.Monitoring;
using PricePulse.Core.Scraping;

namespace PricePulse.Tests.Monitoring;

public class SnapshotDeduplicationTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly PricePulseDbContext _dbContext;

    public SnapshotDeduplicationTests()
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

    private sealed class MockScraper : IMarketplaceScraper
    {
        public MarketplaceType Marketplace => MarketplaceType.Wildberries;
        public ScrapedProductInfo NextResult { get; set; } = new("Test", 1000m, 1200m, true, null, "123");

        public Task<ScrapedProductInfo> ScrapeAsync(string urlOrSku, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(NextResult);
        }
    }

    [Fact]
    public async Task CheckProductAsync_PriceUnchanged_DoesNotCreateNewSnapshot()
    {
        var user = new User { Email = "dedup@test.com" };
        var item = new TrackedItem
        {
            User = user,
            Title = "Наушники",
            Url = "https://www.wildberries.ru/catalog/123/detail.aspx",
            Marketplace = MarketplaceType.Wildberries,
            Sku = "123",
            CurrentPrice = 1000m,
            OriginalPrice = 1200m,
            InStock = true,
            LastCheckedAt = DateTimeOffset.UtcNow.AddHours(-2)
        };
        var initialSnapshot = new PriceSnapshot
        {
            TrackedItem = item,
            Price = 1000m,
            OriginalPrice = 1200m,
            InStock = true,
            RecordedAt = DateTimeOffset.UtcNow.AddHours(-2)
        };

        _dbContext.Users.Add(user);
        _dbContext.TrackedItems.Add(item);
        _dbContext.PriceSnapshots.Add(initialSnapshot);
        await _dbContext.SaveChangesAsync();

        var scraper = new MockScraper { NextResult = new ScrapedProductInfo("Наушники", 1000m, 1200m, true, null, "123") };
        var factory = new ScraperFactory([scraper]);
        var channel = new PriceAlertChannel();
        var evaluator = new RuleEvaluator();

        var monitorService = new PriceMonitorService(_dbContext, factory, evaluator, channel);

        var snapshotCreated = await monitorService.CheckProductAsync(item.Id);

        snapshotCreated.Should().BeFalse();
        (await _dbContext.PriceSnapshots.CountAsync(s => s.TrackedItemId == item.Id)).Should().Be(1);
        
        var updatedItem = await _dbContext.TrackedItems.FindAsync(item.Id);
        updatedItem!.LastCheckedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task CheckProductAsync_PriceChanged_CreatesSnapshotAndPublishesAlert()
    {
        var user = new User { Email = "alert@test.com" };
        var item = new TrackedItem
        {
            User = user,
            Title = "Клавиатура",
            Url = "https://www.wildberries.ru/catalog/456/detail.aspx",
            Marketplace = MarketplaceType.Wildberries,
            Sku = "456",
            CurrentPrice = 2000m,
            OriginalPrice = 2500m,
            InStock = true,
            LastCheckedAt = DateTimeOffset.UtcNow.AddHours(-2)
        };
        var rule = new NotificationRule
        {
            TrackedItem = item,
            TargetPrice = 1600m,
            IsActive = true
        };
        var initialSnapshot = new PriceSnapshot
        {
            TrackedItem = item,
            Price = 2000m,
            OriginalPrice = 2500m,
            InStock = true,
            RecordedAt = DateTimeOffset.UtcNow.AddHours(-2)
        };

        _dbContext.Users.Add(user);
        _dbContext.TrackedItems.Add(item);
        _dbContext.NotificationRules.Add(rule);
        _dbContext.PriceSnapshots.Add(initialSnapshot);
        await _dbContext.SaveChangesAsync();

        var scraper = new MockScraper { NextResult = new ScrapedProductInfo("Клавиатура", 1500m, 2500m, true, null, "456") };
        var factory = new ScraperFactory([scraper]);
        var channel = new PriceAlertChannel();
        var evaluator = new RuleEvaluator();

        var monitorService = new PriceMonitorService(_dbContext, factory, evaluator, channel);

        var snapshotCreated = await monitorService.CheckProductAsync(item.Id);

        snapshotCreated.Should().BeTrue();
        (await _dbContext.PriceSnapshots.CountAsync(s => s.TrackedItemId == item.Id)).Should().Be(2);

        var updatedItem = await _dbContext.TrackedItems.FindAsync(item.Id);
        updatedItem!.CurrentPrice.Should().Be(1500m);

        channel.Reader.TryRead(out var alert).Should().BeTrue();
        alert!.NewPrice.Should().Be(1500m);
        alert.PreviousPrice.Should().Be(2000m);
        alert.TriggerReason.Should().Contain("Целевая цена");
    }
}
