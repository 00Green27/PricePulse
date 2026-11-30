using FluentAssertions;
using PricePulse.Core.Domain.Enums;
using PricePulse.Core.Scraping;

namespace PricePulse.Tests.Scraping;

public class ScraperFactoryTests
{
    private sealed class FakeScraper : IMarketplaceScraper
    {
        public FakeScraper(MarketplaceType marketplace)
        {
            Marketplace = marketplace;
        }

        public MarketplaceType Marketplace { get; }

        public Task<ScrapedProductInfo> ScrapeAsync(string urlOrSku, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new ScrapedProductInfo("Test", 100, null, true, null, "123"));
        }
    }

    [Fact]
    public void GetScraper_ReturnsMatchingScraper()
    {
        var wbScraper = new FakeScraper(MarketplaceType.Wildberries);
        var ozonScraper = new FakeScraper(MarketplaceType.Ozon);
        var ymScraper = new FakeScraper(MarketplaceType.YandexMarket);

        var factory = new ScraperFactory([wbScraper, ozonScraper, ymScraper]);

        factory.GetScraper(MarketplaceType.Wildberries).Should().BeSameAs(wbScraper);
        factory.GetScraper(MarketplaceType.Ozon).Should().BeSameAs(ozonScraper);
        factory.GetScraper(MarketplaceType.YandexMarket).Should().BeSameAs(ymScraper);
    }

    [Fact]
    public void GetScraper_MissingScraper_ThrowsNotSupportedException()
    {
        var factory = new ScraperFactory([]);

        var act = () => factory.GetScraper(MarketplaceType.Wildberries);

        act.Should().Throw<NotSupportedException>();
    }
}
