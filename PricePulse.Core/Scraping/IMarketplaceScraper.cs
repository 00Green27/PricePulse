using PricePulse.Core.Domain.Enums;

namespace PricePulse.Core.Scraping;

public interface IMarketplaceScraper
{
    MarketplaceType Marketplace { get; }
    Task<ScrapedProductInfo> ScrapeAsync(string urlOrSku, CancellationToken cancellationToken = default);
}
