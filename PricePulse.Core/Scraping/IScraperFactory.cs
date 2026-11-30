using PricePulse.Core.Domain.Enums;

namespace PricePulse.Core.Scraping;

public interface IScraperFactory
{
    IMarketplaceScraper GetScraper(MarketplaceType marketplace);
}
