using PricePulse.Core.Domain.Enums;

namespace PricePulse.Core.Scraping;

public record ResolvedUrlInfo(
    string CanonicalUrl,
    MarketplaceType Marketplace,
    string Sku
);
