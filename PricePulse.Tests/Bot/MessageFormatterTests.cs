using FluentAssertions;
using PricePulse.Core.Bot;
using PricePulse.Core.Monitoring;
using PricePulse.Core.Scraping;

namespace PricePulse.Tests.Bot;

public class MessageFormatterTests
{
    [Fact]
    public void FormatAlert_PriceDrop_FormatsReadableNotification()
    {
        var alert = new PriceAlertEvent(
            TrackedItemId: Guid.NewGuid(),
            UserId: Guid.NewGuid(),
            ProductTitle: "Беспроводные наушники Sony",
            ProductUrl: "https://www.wildberries.ru/catalog/123456/detail.aspx",
            PreviousPrice: 20000m,
            NewPrice: 15000m,
            OriginalPrice: 25000m,
            InStock: true,
            TriggerReason: "Цена снизилась на 25.0%: 15 000 ₽ (было 20 000 ₽)"
        );

        var message = MessageFormatter.FormatAlert(alert);

        message.Should().Contain("Беспроводные наушники Sony");
        message.Should().Contain("15 000 ₽");
        message.Should().Contain("20 000 ₽");
        message.Should().Contain("25 000 ₽");
        message.Should().Contain("https://www.wildberries.ru/catalog/123456/detail.aspx");
        message.Should().Contain("-25%");
    }

    [Fact]
    public void FormatProductCheck_InStockProduct_FormatsSummary()
    {
        var product = new ScrapedProductInfo(
            Title: "Кофемашина DeLonghi",
            CurrentPrice: 32000m,
            OriginalPrice: 40000m,
            InStock: true,
            ImageUrl: "https://example.com/img.jpg",
            Sku: "102030"
        );

        var message = MessageFormatter.FormatProductCheck(product, "https://market.yandex.ru/product/102030");

        message.Should().Contain("Кофемашина DeLonghi");
        message.Should().Contain("32 000 ₽");
        message.Should().Contain("40 000 ₽");
        message.Should().Contain("В наличии");
        message.Should().Contain("https://market.yandex.ru/product/102030");
    }

    [Fact]
    public void FormatProductCheck_OutOfStockProduct_FormatsOutOfStock()
    {
        var product = new ScrapedProductInfo(
            Title: "Редкая книга",
            CurrentPrice: 0m,
            OriginalPrice: null,
            InStock: false,
            ImageUrl: null,
            Sku: "998877"
        );

        var message = MessageFormatter.FormatProductCheck(product, "https://www.ozon.ru/product/998877/");

        message.Should().Contain("Редкая книга");
        message.Should().Contain("Нет в наличии");
    }

    [Fact]
    public void FormatStartMessage_ReturnsHelpfulGuide()
    {
        var welcome = MessageFormatter.FormatStartMessage("Иван");

        welcome.Should().Contain("Иван");
        welcome.Should().Contain("PricePulse");
        welcome.Should().Contain("Wildberries");
        welcome.Should().Contain("Ozon");
        welcome.Should().Contain("Яндекс.Маркет");
    }
}
