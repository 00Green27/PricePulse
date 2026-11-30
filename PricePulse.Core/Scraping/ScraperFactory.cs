using PricePulse.Core.Domain.Enums;

namespace PricePulse.Core.Scraping;

public class ScraperFactory : IScraperFactory
{
    private readonly Dictionary<MarketplaceType, IMarketplaceScraper> _scrapers;

    public ScraperFactory(IEnumerable<IMarketplaceScraper> scrapers)
    {
        _scrapers = scrapers.ToDictionary(s => s.Marketplace);
    }

    public IMarketplaceScraper GetScraper(MarketplaceType marketplace)
    {
        if (_scrapers.TryGetValue(marketplace, out var scraper))
        {
            return scraper;
        }

        throw new NotSupportedException($"No scraper registered for marketplace: {marketplace}");
    }
}
