using Bunit;
using FluentAssertions;
using PricePulse.Core.Domain.Entities;
using PricePulse.Core.Domain.Enums;
using PricePulse.Web.Components;

namespace PricePulse.Tests.Web.Components;

public class TrackedItemCardTests : BunitContext
{
    [Fact]
    public void TrackedItemCard_RendersTitlePriceMarketplaceAndStockStatus()
    {
        var item = new TrackedItem
        {
            Id = Guid.NewGuid(),
            Title = "Умная колонка Яндекс Станция",
            Marketplace = MarketplaceType.YandexMarket,
            CurrentPrice = 14990m,
            OriginalPrice = 17990m,
            InStock = true,
            IsActive = true,
            Url = "https://market.yandex.ru/product/123",
            CanonicalUrl = "https://market.yandex.ru/product/123",
            Sku = "123"
        };

        var cut = Render<TrackedItemCard>(parameters => parameters
            .Add(p => p.Item, item));

        cut.Markup.Should().Contain("Умная колонка Яндекс Станция");
        cut.Markup.Should().Contain("14 990 ₽");
        cut.Markup.Should().Contain("17 990 ₽");
        cut.Markup.Should().Contain("Яндекс.Маркет");
        cut.Markup.Should().Contain("В наличии");
    }

    [Fact]
    public void TrackedItemCard_OutOfStock_RendersOutOfStockBadge()
    {
        var item = new TrackedItem
        {
            Id = Guid.NewGuid(),
            Title = "Кроссовки",
            Marketplace = MarketplaceType.Wildberries,
            CurrentPrice = 4500m,
            InStock = false,
            IsActive = true,
            Url = "https://wb.ru/catalog/456/detail.aspx",
            CanonicalUrl = "https://wb.ru/catalog/456/detail.aspx",
            Sku = "456"
        };

        var cut = Render<TrackedItemCard>(parameters => parameters
            .Add(p => p.Item, item));

        cut.Markup.Should().Contain("Wildberries");
        cut.Markup.Should().Contain("Нет в наличии");
    }
}
