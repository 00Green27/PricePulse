using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PricePulse.Core.Data;
using PricePulse.Core.Domain.Entities;
using PricePulse.Core.Domain.Enums;
using Xunit;

namespace PricePulse.Tests.Data;

public class DbContextTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<PricePulseDbContext> _options;

    public DbContextTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        _options = new DbContextOptionsBuilder<PricePulseDbContext>()
            .UseSqlite(_connection)
            .Options;
    }

    [Fact]
    public async Task Can_Create_Database_And_Save_User_With_TrackedItem_And_Snapshots()
    {
        // Arrange
        await using var context = new PricePulseDbContext(_options);
        await context.Database.EnsureCreatedAsync();

        var user = new User
        {
            Email = "test@pricepulse.dev",
            TelegramChatId = 123456789
        };

        var item = new TrackedItem
        {
            User = user,
            Title = "Наушники беспроводные",
            Url = "https://www.wildberries.ru/catalog/123456/detail.aspx",
            CanonicalUrl = "https://www.wildberries.ru/catalog/123456/detail.aspx",
            Marketplace = MarketplaceType.Wildberries,
            Sku = "123456",
            CurrentPrice = 2490m,
            OriginalPrice = 4990m,
            InStock = true
        };

        var snapshot1 = new PriceSnapshot
        {
            TrackedItem = item,
            Price = 2990m,
            OriginalPrice = 4990m,
            RecordedAt = DateTimeOffset.UtcNow.AddDays(-1)
        };

        var snapshot2 = new PriceSnapshot
        {
            TrackedItem = item,
            Price = 2490m,
            OriginalPrice = 4990m,
            RecordedAt = DateTimeOffset.UtcNow
        };

        var rule = new NotificationRule
        {
            TrackedItem = item,
            TargetPrice = 2500m,
            NotifyOnInStock = true
        };

        context.Users.Add(user);
        context.TrackedItems.Add(item);
        context.PriceSnapshots.AddRange(snapshot1, snapshot2);
        context.NotificationRules.Add(rule);
        await context.SaveChangesAsync();

        // Act
        await using var verifyContext = new PricePulseDbContext(_options);
        var loadedItem = await verifyContext.TrackedItems
            .Include(t => t.User)
            .Include(t => t.Snapshots)
            .Include(t => t.NotificationRules)
            .FirstOrDefaultAsync(t => t.Id == item.Id);

        // Assert
        loadedItem.Should().NotBeNull();
        loadedItem!.Title.Should().Be("Наушники беспроводные");
        loadedItem.Marketplace.Should().Be(MarketplaceType.Wildberries);
        loadedItem.CurrentPrice.Should().Be(2490m);
        loadedItem.User.Should().NotBeNull();
        loadedItem.User!.Email.Should().Be("test@pricepulse.dev");
        loadedItem.Snapshots.Should().HaveCount(2);
        loadedItem.NotificationRules.Should().HaveCount(1);
        loadedItem.NotificationRules[0].TargetPrice.Should().Be(2500m);
    }

    [Fact]
    public async Task Cascade_Delete_Removes_Snapshots_And_Rules_When_TrackedItem_Deleted()
    {
        // Arrange
        await using var context = new PricePulseDbContext(_options);
        await context.Database.EnsureCreatedAsync();

        var user = new User { Email = "user@test.com" };
        var item = new TrackedItem
        {
            User = user,
            Title = "Чайник электрический",
            Url = "https://www.ozon.ru/product/78910",
            CanonicalUrl = "https://www.ozon.ru/product/78910",
            Marketplace = MarketplaceType.Ozon,
            Sku = "78910",
            CurrentPrice = 1990m
        };

        var snapshot = new PriceSnapshot
        {
            TrackedItem = item,
            Price = 1990m
        };

        var rule = new NotificationRule
        {
            TrackedItem = item,
            TargetPrice = 1800m
        };

        context.Users.Add(user);
        context.TrackedItems.Add(item);
        context.PriceSnapshots.Add(snapshot);
        context.NotificationRules.Add(rule);
        await context.SaveChangesAsync();

        // Act
        await using var deleteContext = new PricePulseDbContext(_options);
        var itemToDelete = await deleteContext.TrackedItems.FindAsync(item.Id);
        deleteContext.TrackedItems.Remove(itemToDelete!);
        await deleteContext.SaveChangesAsync();

        // Assert
        await using var verifyContext = new PricePulseDbContext(_options);
        var remainingSnapshots = await verifyContext.PriceSnapshots.Where(s => s.TrackedItemId == item.Id).ToListAsync();
        var remainingRules = await verifyContext.NotificationRules.Where(r => r.TrackedItemId == item.Id).ToListAsync();

        remainingSnapshots.Should().BeEmpty();
        remainingRules.Should().BeEmpty();
    }

    public void Dispose()
    {
        _connection.Dispose();
    }
}
