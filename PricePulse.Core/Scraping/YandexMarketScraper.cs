using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using PricePulse.Core.Domain.Enums;
using PricePulse.Core.Exceptions;

namespace PricePulse.Core.Scraping;

public partial class YandexMarketScraper : IMarketplaceScraper
{
    private readonly HttpClient _httpClient;

    [GeneratedRegex(@"\d+")]
    private static partial Regex DigitsRegex();

    [GeneratedRegex(@"(?<num>\d[\d\s\u00a0\u2009\u202f,\.]*)\s*[₽\u20bd]")]
    private static partial Regex PricePatternRegex();

    public YandexMarketScraper(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public MarketplaceType Marketplace => MarketplaceType.YandexMarket;

    public async Task<ScrapedProductInfo> ScrapeAsync(string urlOrSku, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(urlOrSku);

        var sku = ExtractSku(urlOrSku);
        var targetUrl = urlOrSku.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? urlOrSku
            : $"https://market.yandex.ru/card/-/{sku}";

        using var request = new HttpRequestMessage(HttpMethod.Get, targetUrl);
        request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36");
        request.Headers.Accept.ParseAdd("text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8");
        request.Headers.AcceptLanguage.ParseAdd("ru-RU,ru;q=0.9,en-US;q=0.8,en;q=0.7");

        using var response = await _httpClient.SendAsync(request, cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new ProductNotFoundException($"Товар с артикулом {sku} не найден на Яндекс.Маркете", sku);
        }

        var html = await response.Content.ReadAsStringAsync(cancellationToken);

        if (response.StatusCode == HttpStatusCode.Forbidden ||
            response.StatusCode == HttpStatusCode.TooManyRequests ||
            html.Contains("SmartCaptcha", StringComparison.OrdinalIgnoreCase) ||
            html.Contains("ShowCaptcha", StringComparison.OrdinalIgnoreCase))
        {
            throw new MarketplaceUnavailableException(
                $"Яндекс.Маркет заблокировал запрос или требует проверки капчи (HTTP {(int)response.StatusCode}).",
                (int)response.StatusCode);
        }

        var doc = new HtmlDocument();
        doc.LoadHtml(html);

        string? title = null;
        string? imageUrl = null;
        decimal? jsonLdPrice = null;
        var inStock = true;

        if (html.Contains("Нет в продаже", StringComparison.OrdinalIgnoreCase) ||
            html.Contains("Нет в наличии", StringComparison.OrdinalIgnoreCase) ||
            html.Contains("Товар закончился", StringComparison.OrdinalIgnoreCase))
        {
            inStock = false;
        }

        // Try extracting schema.org JSON-LD
        var scriptNodes = doc.DocumentNode.SelectNodes("//script[@type='application/ld+json']");
        if (scriptNodes is not null)
        {
            foreach (var script in scriptNodes)
            {
                try
                {
                    using var jsonDoc = JsonDocument.Parse(script.InnerText);
                    var root = jsonDoc.RootElement;
                    if (root.TryGetProperty("@type", out var typeProp) && typeProp.GetString() == "Product")
                    {
                        if (root.TryGetProperty("name", out var nameProp))
                        {
                            title = nameProp.GetString();
                        }
                        if (root.TryGetProperty("image", out var imgProp))
                        {
                            imageUrl = imgProp.GetString();
                        }
                        if (root.TryGetProperty("offers", out var offersProp))
                        {
                            if (offersProp.TryGetProperty("price", out var priceProp))
                            {
                                if (priceProp.ValueKind == JsonValueKind.Number && priceProp.TryGetDecimal(out var numPrice))
                                {
                                    jsonLdPrice = numPrice;
                                }
                                else if (priceProp.ValueKind == JsonValueKind.String &&
                                         decimal.TryParse(priceProp.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedPrice))
                                {
                                    jsonLdPrice = parsedPrice;
                                }
                            }
                            if (offersProp.TryGetProperty("availability", out var availProp))
                            {
                                var availStr = availProp.GetString() ?? string.Empty;
                                if (availStr.Contains("OutOfStock", StringComparison.OrdinalIgnoreCase))
                                {
                                    inStock = false;
                                }
                            }
                        }
                    }
                }
                catch
                {
                    // Ignore JSON-LD parse errors
                }
            }
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            var ogTitle = doc.DocumentNode.SelectSingleNode("//meta[@property='og:title']")?.GetAttributeValue("content", null);
            title = ogTitle ?? doc.DocumentNode.SelectSingleNode("//title")?.InnerText.Trim();
        }

        if (string.IsNullOrWhiteSpace(imageUrl))
        {
            imageUrl = doc.DocumentNode.SelectSingleNode("//meta[@property='og:image']")?.GetAttributeValue("content", null);
        }

        // Crossed out / old price
        decimal? originalPrice = null;
        var crossedNodes = doc.DocumentNode.SelectNodes("//*[contains(@style, 'line-through') or contains(@data-auto, 'price-old') or contains(@class, 'price-old') or self::del or self::s]");
        if (crossedNodes is not null)
        {
            foreach (var node in crossedNodes)
            {
                var match = PricePatternRegex().Match(node.InnerText);
                if (match.Success)
                {
                    var cleanStr = CleanPriceString(match.Groups["num"].Value);
                    if (decimal.TryParse(cleanStr, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedCrossed) && parsedCrossed > 0)
                    {
                        originalPrice = parsedCrossed;
                        break;
                    }
                }
            }
        }

        decimal currentPrice = 0;
        var mainPriceZone = doc.DocumentNode.SelectSingleNode(
            "(//*[contains(@data-zone-name, 'price') and not(.//a[contains(@href, '/card/') or contains(@href, '/product')])])[1]");

        var priceNodes = mainPriceZone is not null
            ? mainPriceZone.SelectNodes(".//*[contains(@data-auto, 'price-current')] | .//*[text()[contains(., '₽') or contains(., '\u20bd')]]")
            : doc.DocumentNode.SelectNodes("//*[contains(@data-auto, 'price-current') and not(ancestor::*[.//a[contains(@href, '/card/') or contains(@href, '/product')]])]//*[text()[contains(., '₽') or contains(., '\u20bd')]]")
              ?? doc.DocumentNode.SelectNodes("//*[contains(@data-auto, 'price-current') and not(ancestor::*[.//a[contains(@href, '/card/') or contains(@href, '/product')]])]");

        var collectedPrices = new List<decimal>();
        if (priceNodes is not null)
        {
            foreach (var node in priceNodes)
            {
                if (node.InnerText.Contains("/шт", StringComparison.OrdinalIgnoreCase) ||
                    node.InnerText.Contains("за шт", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var match = PricePatternRegex().Match(node.InnerText);
                if (match.Success)
                {
                    var clean = CleanPriceString(match.Groups["num"].Value);
                    if (decimal.TryParse(clean, NumberStyles.Any, CultureInfo.InvariantCulture, out var p) && p > 0)
                    {
                        if (originalPrice is null || p != originalPrice.Value)
                        {
                            collectedPrices.Add(p);
                        }
                    }
                }
            }
        }

        if (collectedPrices.Count > 0)
        {
            currentPrice = collectedPrices.Min();
        }
        else if (jsonLdPrice.HasValue && jsonLdPrice.Value > 0)
        {
            currentPrice = jsonLdPrice.Value;
        }

        // Try extracting from window.__PRELOADED_STATE__ if current price is still 0
        if (currentPrice == 0)
        {
            var preloadedMatch = Regex.Match(html, @"window\.__PRELOADED_STATE__\s*=\s*(?<json>\{.+?\});", RegexOptions.Singleline);
            if (!preloadedMatch.Success)
            {
                preloadedMatch = Regex.Match(html, @"<script[^>]*id=""__PRELOADED_STATE__""[^>]*>(?<json>\{.+?\})</script>", RegexOptions.Singleline);
            }

            if (preloadedMatch.Success)
            {
                try
                {
                    using var preloadedDoc = JsonDocument.Parse(preloadedMatch.Groups["json"].Value);
                    if (TryExtractPriceFromPreloadedState(preloadedDoc.RootElement, out var extractedPrice, out var extractedOrigPrice))
                    {
                        currentPrice = extractedPrice;
                        if (originalPrice is null && extractedOrigPrice.HasValue)
                        {
                            originalPrice = extractedOrigPrice;
                        }
                    }
                }
                catch
                {
                    // Ignore JSON parsing failure for preloaded state
                }
            }
        }

        title ??= $"Яндекс Маркет товар #{sku}";

        return new ScrapedProductInfo(
            Title: title,
            CurrentPrice: currentPrice,
            OriginalPrice: originalPrice,
            InStock: inStock,
            ImageUrl: imageUrl,
            Sku: sku,
            RawData: html
        );
    }

    private static string ExtractSku(string urlOrSku)
    {
        var match = UrlResolver.YandexMarketSkuRegex().Match(urlOrSku);
        if (match.Success)
        {
            return match.Groups["sku"].Value;
        }

        var digitsMatch = DigitsRegex().Match(urlOrSku);
        if (digitsMatch.Success)
        {
            return digitsMatch.Value;
        }

        return urlOrSku;
    }

    private static string CleanPriceString(string raw)
    {
        var withoutSpaces = Regex.Replace(raw, @"[\s\u00a0\u2009\u202f]+", "");
        return Regex.Replace(withoutSpaces, @"[^\d,\.]", "").Replace(',', '.');
    }

    private static bool TryExtractPriceFromPreloadedState(JsonElement element, out decimal price, out decimal? origPrice)
    {
        price = 0;
        origPrice = null;

        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty("price", out var priceElem))
            {
                if (priceElem.ValueKind == JsonValueKind.Number && priceElem.TryGetDecimal(out var directNum) && directNum > 0)
                {
                    price = directNum;
                }
                else if (priceElem.ValueKind == JsonValueKind.Object)
                {
                    if (priceElem.TryGetProperty("value", out var valProp) && valProp.TryGetDecimal(out var valNum) && valNum > 0)
                    {
                        price = valNum;
                    }
                    if (priceElem.TryGetProperty("beforeDiscount", out var origProp) && origProp.TryGetDecimal(out var origNum) && origNum > 0)
                    {
                        origPrice = origNum;
                    }
                }

                if (price > 0) return true;
            }

            foreach (var prop in element.EnumerateObject())
            {
                if (prop.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                {
                    if (TryExtractPriceFromPreloadedState(prop.Value, out price, out origPrice))
                    {
                        return true;
                    }
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                if (item.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                {
                    if (TryExtractPriceFromPreloadedState(item, out price, out origPrice))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }
}
