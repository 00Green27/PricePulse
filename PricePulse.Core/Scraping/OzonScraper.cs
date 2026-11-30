using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using PricePulse.Core.Domain.Enums;
using PricePulse.Core.Exceptions;

namespace PricePulse.Core.Scraping;

public partial class OzonScraper : IMarketplaceScraper
{
    private const string AntibotMessage = "Ozon временно заблокировал доступ к товару (Antibot Challenge).";

    // Идентификатор антибот-заглушки вида fab_chlg_20261127203345_01M8FBDJ4K0GVP5ZGFYVMMD954
    private const string FabChallengeMarker = "fab_chlg_";
    private const string PriceWidgetMarkup = "data-widget=\"webPrice\"";

    private const string WebPriceXPath =
        "//div[@data-widget='webPrice']//*[text()[contains(., '₽')]]";
    private const string DataAutoPriceXPath = "//*[contains(@data-auto, 'price')]";
    private const string CrossedOutXPath =
        "//*[contains(@style, 'line-through') or self::del or self::s or contains(@class, 'originalPrice') or contains(@class, 'oldPrice')]";
    private const string WebPriceOriginalXPath =
        "//div[@data-widget='webPrice']//span[contains(@class, 'tsBody400Small')]";

    private static readonly string[] NotFoundMarkers =
    [
        "Страница не найдена",
        "Такой страницы не существует"
    ];

    private static readonly string[] OutOfStockMarkers =
    [
        "Товар закончился",
        "Нет в наличии",
        "Этот товар закончился",
        "Узнать о поступлении"
    ];

    private static readonly string[] BlockedTitleMarkers =
    [
        "Доступ ограничен",
        "Ой!"
    ];

    private static readonly string[] AntibotMarkers =
    [
        "Доступ ограничен",
        "challenge-platform",
        "abt-challenge",
        "убедиться, что вы не робот",
        "incident_id="
    ];

    private readonly IOzonBrowserService _browserService;

    [GeneratedRegex(@"\bproduct/(?:[^\s/?#]+-)?(?<sku>\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex SkuFromUrlRegex();

    [GeneratedRegex(@"\d+")]
    private static partial Regex DigitsRegex();

    [GeneratedRegex(@"(?<num>\d[\d\s\u00a0\u2009\u202f,\.]*)\s*[₽\u20bd]")]
    private static partial Regex PricePatternRegex();

    [GeneratedRegex(@"Похоже,\s*нет(?:\s|&nbsp;|&#160;|&#x0*a0;)+соединения", RegexOptions.IgnoreCase)]
    private static partial Regex NoConnectionChallengeRegex();

    [GeneratedRegex(@"[\s\u00a0\u2009\u202f]+")]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"[^\d,\.]")]
    private static partial Regex NonNumericRegex();

    [GeneratedRegex(@"(?:за\s+\d*\s*(?:шт|кг|г|мл|л|м|см|уп)|/\s*(?:шт|кг|г|мл|л)\b)", RegexOptions.IgnoreCase)]
    private static partial Regex UnitPriceRegex();

    public OzonScraper(IOzonBrowserService browserService)
    {
        _browserService = browserService;
    }

    public MarketplaceType Marketplace => MarketplaceType.Ozon;

    public async Task<ScrapedProductInfo> ScrapeAsync(string urlOrSku, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(urlOrSku);

        var sku = ExtractSku(urlOrSku);
        var targetUrl = urlOrSku.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? urlOrSku
            : $"https://www.ozon.ru/product/{sku}/";

        var html = await _browserService.GetPageHtmlAsync(targetUrl, cancellationToken);

        if (ContainsAny(html, NotFoundMarkers))
        {
            throw new ProductNotFoundException($"Товар с артикулом {sku} не найден на Ozon", sku);
        }

        if (IsAntibotChallenge(html))
        {
            throw new MarketplaceUnavailableException(AntibotMessage);
        }

        var doc = new HtmlDocument();
        doc.LoadHtml(html);

        var jsonLd = ParseJsonLdProduct(doc);

        var title = !string.IsNullOrWhiteSpace(jsonLd?.Title) ? jsonLd!.Title : ExtractFallbackTitle(doc);
        var imageUrl = !string.IsNullOrWhiteSpace(jsonLd?.ImageUrl) ? jsonLd!.ImageUrl : ExtractFallbackImage(doc);
        var inStock = jsonLd?.InStock != false && !HasVisibleOutOfStockText(doc);

        var originalPrice = ExtractOriginalPrice(doc);
        var currentPrice = ExtractCurrentPrice(doc, originalPrice, jsonLd?.Price);

        if (title is not null && IsBlockedTitle(title))
        {
            throw new MarketplaceUnavailableException(AntibotMessage);
        }

        title ??= $"Ozon товар #{sku}";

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

    internal static bool IsAntibotChallenge(string html) =>
        ContainsAny(html, AntibotMarkers) ||
        NoConnectionChallengeRegex().IsMatch(html) ||
        HasFabChallengeMarker(html);

    /// <summary>
    /// Заглушка содержит fab_chlg_; на нормальной карточке товара есть виджет цены,
    /// поэтому при его наличии маркер игнорируем (защита от ложных срабатываний).
    /// </summary>
    private static bool HasFabChallengeMarker(string html) =>
        html.Contains(FabChallengeMarker, StringComparison.Ordinal) &&
        !html.Contains(PriceWidgetMarkup, StringComparison.OrdinalIgnoreCase);

    // ───────────────────────── SKU ─────────────────────────

    private static string ExtractSku(string urlOrSku)
    {
        var match = SkuFromUrlRegex().Match(urlOrSku);
        if (match.Success)
        {
            return match.Groups["sku"].Value;
        }

        var digitsMatch = DigitsRegex().Match(urlOrSku);
        return digitsMatch.Success ? digitsMatch.Value : urlOrSku;
    }

    // ───────────────────────── title / image ─────────────────────────

    private static string? ExtractFallbackTitle(HtmlDocument doc)
    {
        var ogTitle = doc.DocumentNode.SelectSingleNode("//meta[@property='og:title']")
            ?.GetAttributeValue("content", null);
        var rawTitle = ogTitle ?? doc.DocumentNode.SelectSingleNode("//title")?.InnerText;

        return string.IsNullOrWhiteSpace(rawTitle) ? null : HtmlEntity.DeEntitize(rawTitle).Trim();
    }

    private static string? ExtractFallbackImage(HtmlDocument doc) =>
        doc.DocumentNode.SelectSingleNode("//meta[@property='og:image']")?.GetAttributeValue("content", null);

    private static bool IsBlockedTitle(string title) =>
        NoConnectionChallengeRegex().IsMatch(title) || ContainsAny(title, BlockedTitleMarkers);

    // ───────────────────────── prices ─────────────────────────

    private static decimal? ExtractOriginalPrice(HtmlDocument doc)
    {
        var nodes = doc.DocumentNode.SelectNodes(CrossedOutXPath)
            ?? doc.DocumentNode.SelectNodes(WebPriceOriginalXPath);
        if (nodes is null)
        {
            return null;
        }

        foreach (var node in nodes)
        {
            if (TryParsePrice(node.InnerText, out var price))
            {
                return price;
            }
        }

        return null;
    }

    private static decimal ExtractCurrentPrice(HtmlDocument doc, decimal? originalPrice, decimal? jsonLdPrice)
    {
        var nodes = doc.DocumentNode.SelectNodes(WebPriceXPath)
            ?? doc.DocumentNode.SelectNodes(DataAutoPriceXPath);

        var prices = new List<decimal>();
        if (nodes is not null)
        {
            foreach (var node in nodes)
            {
                // Зачёркнутую (старую) цену в текущие не берём.
                if (TryParsePrice(node.InnerText, out var price) && price != originalPrice)
                {
                    prices.Add(price);
                }
            }
        }

        if (prices.Count > 0)
        {
            return prices.Min();
        }

        return jsonLdPrice is > 0 ? jsonLdPrice.Value : 0m;
    }

    private static bool TryParsePrice(string text, out decimal price)
    {
        price = 0;

        var decoded = HtmlEntity.DeEntitize(text);
        if (UnitPriceRegex().IsMatch(decoded))
        {
            return false;
        }

        var match = PricePatternRegex().Match(decoded);
        if (!match.Success)
        {
            return false;
        }

        var clean = CleanPriceString(match.Groups["num"].Value);
        return decimal.TryParse(clean, NumberStyles.Any, CultureInfo.InvariantCulture, out price) && price > 0;
    }

    private static string CleanPriceString(string raw)
    {
        var withoutSpaces = WhitespaceRegex().Replace(raw, "");
        return NonNumericRegex().Replace(withoutSpaces, "").Replace(',', '.');
    }

    // ───────────────────────── JSON-LD ─────────────────────────

    private sealed record JsonLdProduct(string? Title, string? ImageUrl, decimal? Price, bool? InStock);

    private static JsonLdProduct? ParseJsonLdProduct(HtmlDocument doc)
    {
        var scripts = doc.DocumentNode.SelectNodes("//script[@type='application/ld+json']");
        if (scripts is null)
        {
            return null;
        }

        foreach (var script in scripts)
        {
            try
            {
                using var json = JsonDocument.Parse(script.InnerText);
                foreach (var candidate in EnumerateCandidates(json.RootElement))
                {
                    if (IsProduct(candidate))
                    {
                        return ReadProduct(candidate);
                    }
                }
            }
            catch (JsonException)
            {
                // Некорректный JSON-LD игнорируем
            }
        }

        return null;
    }

    /// <summary>Корень, элементы корневого массива или содержимое @graph.</summary>
    private static IEnumerable<JsonElement> EnumerateCandidates(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in root.EnumerateArray())
            {
                yield return item;
            }

            yield break;
        }

        yield return root;

        if (root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("@graph", out var graph) &&
            graph.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in graph.EnumerateArray())
            {
                yield return item;
            }
        }
    }

    private static bool IsProduct(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty("@type", out var type))
        {
            return false;
        }

        return type.ValueKind switch
        {
            JsonValueKind.String => type.GetString() == "Product",
            JsonValueKind.Array => type.EnumerateArray()
                .Any(t => t.ValueKind == JsonValueKind.String && t.GetString() == "Product"),
            _ => false
        };
    }

    private static JsonLdProduct ReadProduct(JsonElement product)
    {
        decimal? price = null;
        bool? inStock = null;

        if (product.TryGetProperty("offers", out var offers))
        {
            var offer = offers.ValueKind == JsonValueKind.Array
                ? offers.EnumerateArray().FirstOrDefault()
                : offers;

            if (offer.ValueKind == JsonValueKind.Object)
            {
                price = ReadDecimal(offer, "price") ?? ReadDecimal(offer, "lowPrice");

                var availability = ReadString(offer, "availability");
                if (availability is not null)
                {
                    inStock = !availability.Contains("OutOfStock", StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        return new JsonLdProduct(
            Title: ReadString(product, "name"),
            ImageUrl: ReadImage(product),
            Price: price,
            InStock: inStock);
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(name, out var prop) &&
        prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static decimal? ReadDecimal(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var prop))
        {
            return null;
        }

        return prop.ValueKind switch
        {
            JsonValueKind.Number when prop.TryGetDecimal(out var number) => number,
            JsonValueKind.String when decimal.TryParse(
                prop.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null
        };
    }

    /// <summary>image может быть строкой, массивом строк или объектом ImageObject.</summary>
    private static string? ReadImage(JsonElement product)
    {
        if (!product.TryGetProperty("image", out var image))
        {
            return null;
        }

        switch (image.ValueKind)
        {
            case JsonValueKind.String:
                return image.GetString();

            case JsonValueKind.Array:
                foreach (var item in image.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        return item.GetString();
                    }

                    if (ReadString(item, "url") is { } itemUrl)
                    {
                        return itemUrl;
                    }
                }

                return null;

            case JsonValueKind.Object:
                return ReadString(image, "url");

            default:
                return null;
        }
    }

    // ───────────────────────── helpers ─────────────────────────

    private static bool HasVisibleOutOfStockText(HtmlDocument doc)
    {
        var textNodes = doc.DocumentNode.SelectNodes(
            "//text()[not(ancestor::script or ancestor::style or ancestor::noscript or ancestor::head)]");
        if (textNodes is null)
        {
            return false;
        }

        foreach (var node in textNodes)
        {
            var text = HtmlEntity.DeEntitize(node.InnerText);
            if (ContainsAny(text, OutOfStockMarkers))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsAny(string text, string[] markers)
    {
        foreach (var marker in markers)
        {
            if (text.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
