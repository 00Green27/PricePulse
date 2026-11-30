namespace PricePulse.Core.Scraping;

public record ScrapedProductInfo(
    string Title,
    decimal CurrentPrice,
    decimal? OriginalPrice,
    bool InStock,
    string? ImageUrl,
    string Sku,
    string? RawData = null
);
