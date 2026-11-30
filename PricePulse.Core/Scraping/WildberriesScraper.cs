using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using PricePulse.Core.Domain.Enums;
using PricePulse.Core.Exceptions;

namespace PricePulse.Core.Scraping;

public partial class WildberriesScraper : IMarketplaceScraper
{
    private readonly HttpClient _httpClient;
    private readonly IBrowserService? _browserService;

    [GeneratedRegex(@"\d+")]
    private static partial Regex DigitsRegex();

    [GeneratedRegex(@"(?<num>\d[\d\s\u00a0\u2009\u202f,\.]*)\s*[₽\u20bd]")]
    private static partial Regex PricePatternRegex();

    public WildberriesScraper(HttpClient httpClient, IBrowserService? browserService = null)
    {
        _httpClient = httpClient;
        _browserService = browserService;
    }

    public MarketplaceType Marketplace => MarketplaceType.Wildberries;

    public static int GetBasketNumber(int nmId)
    {
        var vol = nmId / 100_000;
        return vol switch
        {
            <= 143 => 1,
            <= 287 => 2,
            <= 431 => 3,
            <= 719 => 4,
            <= 1007 => 5,
            <= 1061 => 6,
            <= 1115 => 7,
            <= 1169 => 8,
            <= 1313 => 9,
            <= 1601 => 10,
            <= 1655 => 11,
            <= 1919 => 12,
            <= 2045 => 13,
            <= 2189 => 14,
            <= 2405 => 15,
            <= 2621 => 16,
            <= 2837 => 17,
            <= 3053 => 18,
            <= 3269 => 19,
            <= 3485 => 20,
            <= 3701 => 21,
            <= 3917 => 22,
            <= 4133 => 23,
            <= 4349 => 24,
            <= 4565 => 25,
            <= 4781 => 26,
            <= 4997 => 27,
            <= 5213 => 28,
            <= 5429 => 29,
            <= 5645 => 30,
            <= 6131 => 31,
            <= 6499 => 32,
            <= 6799 => 33,
            <= 7099 => 34,
            <= 7399 => 35,
            <= 7699 => 36,
            <= 7999 => 37,
            <= 8399 => 38,
            <= 8799 => 39,
            <= 9199 => 40,
            <= 9699 => 41,
            <= 10399 => 42,
            <= 11999 => 43,
            <= 12799 => 44,
            <= 13599 => 45,
            <= 14399 => 46,
            _ => 47
        };
    }

    public static string BuildCdnBaseUrl(int nmId, int? basketOverride = null)
    {
        var vol = nmId / 100_000;
        var part = nmId / 1000;
        var basket = basketOverride ?? GetBasketNumber(nmId);
        return $"https://basket-{basket:D2}.wbbasket.ru/vol{vol}/part{part}/{nmId}";
    }

    public static string BuildCardJsonUrl(int nmId, int? basketOverride = null) =>
        $"{BuildCdnBaseUrl(nmId, basketOverride)}/info/ru/card.json";

    public static string BuildPriceHistoryUrl(int nmId, int? basketOverride = null) =>
        $"{BuildCdnBaseUrl(nmId, basketOverride)}/info/price-history.json";

    public static string BuildImageUrl(int nmId, int? basketOverride = null) =>
        $"{BuildCdnBaseUrl(nmId, basketOverride)}/images/big/1.webp";

    /// <summary>
    /// WB reshards baskets periodically. When the static mapping is stale,
    /// probe a few nearby basket numbers to find the right one.
    /// </summary>
    private async Task<int?> ProbeBasketAsync(int nmId, CancellationToken cancellationToken)
    {
        var predicted = GetBasketNumber(nmId);
        // Probe predicted ± 3 baskets (capped at 1..50)
        var candidates = Enumerable.Range(Math.Max(1, predicted - 3), 7)
            .Where(b => b >= 1 && b <= 50 && b != predicted);

        foreach (var basket in candidates)
        {
            var probeUrl = BuildCardJsonUrl(nmId, basket);
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Head, probeUrl);
                AddMobileHeaders(req);
                using var resp = await _httpClient.SendAsync(req, cancellationToken);
                if (resp.IsSuccessStatusCode)
                    return basket;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // keep trying
            }
        }

        return null;
    }

    public async Task<ScrapedProductInfo> ScrapeAsync(string urlOrSku, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(urlOrSku);

        var match = DigitsRegex().Match(urlOrSku);
        if (!match.Success || !int.TryParse(match.Value, out var nmId))
        {
            throw new ArgumentException($"Cannot extract Wildberries SKU from {urlOrSku}", nameof(urlOrSku));
        }

        int? resolvedBasket = null;
        var cardJsonUrl = BuildCardJsonUrl(nmId);
        var priceHistoryUrl = BuildPriceHistoryUrl(nmId);

        string? title = null;
        string? cardJsonRaw = null;
        string? detailJsonRaw = null;
        string? browserRaw = null;
        decimal currentPrice = 0;
        decimal? originalPrice = null;
        var inStock = false;

        // 1. Fetch metadata from CDN card.json (try predicted basket, then probe neighbors)
        try
        {
            using var cardRequest = new HttpRequestMessage(HttpMethod.Get, cardJsonUrl);
            AddMobileHeaders(cardRequest);

            using var cardResponse = await _httpClient.SendAsync(cardRequest, cancellationToken);
            if (cardResponse.IsSuccessStatusCode)
            {
                cardJsonRaw = await cardResponse.Content.ReadAsStringAsync(cancellationToken);
            }
            else if (cardResponse.StatusCode == HttpStatusCode.NotFound)
            {
                // Basket mapping may be stale; probe nearby baskets
                resolvedBasket = await ProbeBasketAsync(nmId, cancellationToken);
                if (resolvedBasket is not null)
                {
                    cardJsonUrl = BuildCardJsonUrl(nmId, resolvedBasket);
                    priceHistoryUrl = BuildPriceHistoryUrl(nmId, resolvedBasket);

                    using var retryRequest = new HttpRequestMessage(HttpMethod.Get, cardJsonUrl);
                    AddMobileHeaders(retryRequest);
                    using var retryResponse = await _httpClient.SendAsync(retryRequest, cancellationToken);
                    if (retryResponse.IsSuccessStatusCode)
                    {
                        cardJsonRaw = await retryResponse.Content.ReadAsStringAsync(cancellationToken);
                    }
                }
            }

            if (cardJsonRaw is not null)
            {
                using var cardDoc = JsonDocument.Parse(cardJsonRaw);
                var root = cardDoc.RootElement;

                if (root.TryGetProperty("imt_name", out var imtNameProp) && !string.IsNullOrWhiteSpace(imtNameProp.GetString()))
                {
                    title = imtNameProp.GetString();
                }
                else if (root.TryGetProperty("name", out var nameProp) && !string.IsNullOrWhiteSpace(nameProp.GetString()))
                {
                    title = nameProp.GetString();
                }
                else if (root.TryGetProperty("subj_name", out var subjNameProp))
                {
                    title = subjNameProp.GetString();
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fall back to detail endpoint or price history
        }

        // 2. Try fetching price history from CDN price-history.json (not blocked by WBaas)
        try
        {
            using var historyRequest = new HttpRequestMessage(HttpMethod.Get, priceHistoryUrl);
            AddMobileHeaders(historyRequest);

            using var historyResponse = await _httpClient.SendAsync(historyRequest, cancellationToken);
            if (historyResponse.IsSuccessStatusCode)
            {
                var historyRaw = await historyResponse.Content.ReadAsStringAsync(cancellationToken);
                using var historyDoc = JsonDocument.Parse(historyRaw);
                var historyElem = historyDoc.RootElement;

                if (historyElem.ValueKind == JsonValueKind.Array && historyElem.GetArrayLength() > 0)
                {
                    var count = historyElem.GetArrayLength();
                    var latest = historyElem[count - 1];
                    if (latest.TryGetProperty("price", out var priceObj) && priceObj.TryGetProperty("RUB", out var rubProp))
                    {
                        currentPrice = rubProp.GetInt64() / 100m;
                        inStock = currentPrice > 0;
                    }

                    decimal maxPrice = 0;
                    for (var i = 0; i < count; i++)
                    {
                        if (historyElem[i].TryGetProperty("price", out var pObj) && pObj.TryGetProperty("RUB", out var pRub))
                        {
                            var p = pRub.GetInt64() / 100m;
                            if (p > maxPrice) maxPrice = p;
                        }
                    }

                    if (maxPrice > currentPrice)
                    {
                        originalPrice = maxPrice;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Ignore CDN price history error and try detail endpoint
        }

        // 3. Try detail endpoint for live prices and stock levels
        var detailApiUrls = new[]
        {
            $"https://card.wb.ru/cards/v4/detail?appType=1&curr=rub&dest=-1257786&spp=30&nm={nmId}",
            $"https://card.wb.ru/cards/v2/detail?appType=1&curr=rub&dest=-1257786&nm={nmId}"
        };

        HttpResponseMessage? detailResponse = null;
        foreach (var detailUrl in detailApiUrls)
        {
            try
            {
                using var detailRequest = new HttpRequestMessage(HttpMethod.Get, detailUrl);
                AddMobileHeaders(detailRequest);

                var resp = await _httpClient.SendAsync(detailRequest, cancellationToken);
                detailResponse?.Dispose();
                detailResponse = resp;

                if (resp.IsSuccessStatusCode)
                {
                    break;
                }
            }
            catch (HttpRequestException ex)
            {
                if (currentPrice == 0 && _browserService is null)
                {
                    throw new MarketplaceUnavailableException(
                        $"Не удалось установить защищенное соединение с Wildberries: {ex.Message}", ex);
                }
            }
        }

        if (detailResponse is not null)
        {
            using (detailResponse)
            {
                if (detailResponse.IsSuccessStatusCode)
                {
                    detailJsonRaw = await detailResponse.Content.ReadAsStringAsync(cancellationToken);
                    using var detailDoc = JsonDocument.Parse(detailJsonRaw);
                    var detailRoot = detailDoc.RootElement;

                    if (!detailRoot.TryGetProperty("data", out var dataElem) ||
                        !dataElem.TryGetProperty("products", out var productsElem) ||
                        productsElem.ValueKind != JsonValueKind.Array ||
                        productsElem.GetArrayLength() == 0)
                    {
                        if (currentPrice == 0 && _browserService is null)
                        {
                            throw new ProductNotFoundException($"Товар с артикулом {nmId} не найден на Wildberries", nmId.ToString());
                        }
                    }
                    else
                    {
                        var product = productsElem[0];

                        if (string.IsNullOrWhiteSpace(title) && product.TryGetProperty("name", out var prodNameProp))
                        {
                            title = prodNameProp.GetString();
                        }

                        if (product.TryGetProperty("salePriceU", out var salePriceProp))
                        {
                            currentPrice = salePriceProp.GetInt64() / 100m;
                        }

                        if (product.TryGetProperty("priceU", out var priceProp))
                        {
                            originalPrice = priceProp.GetInt64() / 100m;
                        }

                        int? totalQuantity = null;
                        if (product.TryGetProperty("totalQuantity", out var tqProp) && tqProp.ValueKind == JsonValueKind.Number)
                        {
                            totalQuantity = tqProp.GetInt32();
                        }

                        var hasStockInSizes = false;
                        var hasSizesArray = false;
                        if (product.TryGetProperty("sizes", out var sizesElem) && sizesElem.ValueKind == JsonValueKind.Array)
                        {
                            hasSizesArray = true;
                            foreach (var size in sizesElem.EnumerateArray())
                            {
                                if (size.TryGetProperty("stocks", out var stocksElem) && stocksElem.ValueKind == JsonValueKind.Array)
                                {
                                    foreach (var stock in stocksElem.EnumerateArray())
                                    {
                                        if (stock.TryGetProperty("qty", out var qtyProp) && qtyProp.GetInt32() > 0)
                                        {
                                            hasStockInSizes = true;
                                            break;
                                        }
                                    }
                                }

                                if (hasStockInSizes)
                                {
                                    break;
                                }
                            }
                        }

                        inStock = (totalQuantity.HasValue && totalQuantity.Value > 0) ||
                                  hasStockInSizes ||
                                  (!totalQuantity.HasValue && !hasSizesArray && currentPrice > 0);
                    }
                }
            }
        }

        // 4. Browser fallback: if price is still missing (e.g. HTTP detail got 403/blocked) and browser service is available
        if (currentPrice == 0 && _browserService is not null)
        {
            try
            {
                var targetUrl = urlOrSku.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? urlOrSku
                    : $"https://www.wildberries.ru/catalog/{nmId}/detail.aspx";

                var html = await _browserService.GetPageHtmlAsync(targetUrl, cancellationToken);
                browserRaw = html;
                ParseHtmlProduct(html, nmId, ref title, ref currentPrice, ref originalPrice, ref inStock);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Fall through to standard validation/exception
            }
        }

        // 5. If price is still 0 after all attempts and detail endpoint returned an error status
        if (currentPrice == 0 && detailResponse is not null && !detailResponse.IsSuccessStatusCode)
        {
            if (detailResponse.StatusCode == HttpStatusCode.Forbidden || detailResponse.StatusCode == HttpStatusCode.TooManyRequests)
            {
                throw new MarketplaceUnavailableException(
                    $"Wildberries временно заблокировал доступ к товару #{nmId} (HTTP {(int)detailResponse.StatusCode}).",
                    (int)detailResponse.StatusCode);
            }

            throw new MarketplaceUnavailableException(
                $"Wildberries вернул ошибку при запросе товара #{nmId}: HTTP {(int)detailResponse.StatusCode}",
                (int)detailResponse.StatusCode);
        }

        if (currentPrice == 0 && string.IsNullOrWhiteSpace(title))
        {
            throw new ProductNotFoundException($"Товар с артикулом {nmId} не найден на Wildberries", nmId.ToString());
        }

        title ??= $"Wildberries товар #{nmId}";
        var imageUrl = BuildImageUrl(nmId, resolvedBasket);
        var combinedRaw = detailJsonRaw ?? cardJsonRaw ?? browserRaw;

        return new ScrapedProductInfo(
            Title: title,
            CurrentPrice: currentPrice,
            OriginalPrice: originalPrice,
            InStock: inStock,
            ImageUrl: imageUrl,
            Sku: nmId.ToString(),
            RawData: combinedRaw
        );
    }

    public static void ParseHtmlProduct(
        string html,
        int nmId,
        ref string? title,
        ref decimal currentPrice,
        ref decimal? originalPrice,
        ref bool inStock)
    {
        if (string.IsNullOrWhiteSpace(html)) return;

        var doc = new HtmlDocument();
        doc.LoadHtml(html);

        // 1. JSON-LD Schema.org Product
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
                        if (string.IsNullOrWhiteSpace(title) && root.TryGetProperty("name", out var nameProp))
                        {
                            title = nameProp.GetString();
                        }
                        if (root.TryGetProperty("offers", out var offersProp))
                        {
                            if (currentPrice == 0 && offersProp.TryGetProperty("price", out var priceProp))
                            {
                                if (priceProp.ValueKind == JsonValueKind.String &&
                                    decimal.TryParse(priceProp.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedPrice) &&
                                    parsedPrice > 0)
                                {
                                    currentPrice = parsedPrice;
                                }
                                else if (priceProp.ValueKind == JsonValueKind.Number &&
                                         priceProp.TryGetDecimal(out var decPrice) &&
                                         decPrice > 0)
                                {
                                    currentPrice = decPrice;
                                }
                            }
                            if (offersProp.TryGetProperty("availability", out var availProp))
                            {
                                var availStr = availProp.GetString() ?? string.Empty;
                                if (availStr.Contains("InStock", StringComparison.OrdinalIgnoreCase))
                                {
                                    inStock = true;
                                }
                                else if (availStr.Contains("OutOfStock", StringComparison.OrdinalIgnoreCase))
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

        // 2. Title fallback
        if (string.IsNullOrWhiteSpace(title))
        {
            var titleNode = doc.DocumentNode.SelectSingleNode("//*[contains(@class, 'productTitle')] | //*[contains(@class, 'productImtName')] | //*[@data-testid='product-title'] | //h1");
            if (titleNode is not null && !string.IsNullOrWhiteSpace(titleNode.InnerText))
            {
                title = HtmlEntity.DeEntitize(titleNode.InnerText).Trim();
            }
            else
            {
                var ogTitle = doc.DocumentNode.SelectSingleNode("//meta[@property='og:title']")?.GetAttributeValue("content", null);
                if (!string.IsNullOrWhiteSpace(ogTitle))
                {
                    title = HtmlEntity.DeEntitize(ogTitle).Trim();
                }
            }
        }

        // 3. Meta tags for price
        if (currentPrice == 0)
        {
            var metaPrice = doc.DocumentNode.SelectSingleNode("//meta[@property='product:price:amount']")?.GetAttributeValue("content", null)
                ?? doc.DocumentNode.SelectSingleNode("//meta[@itemprop='price']")?.GetAttributeValue("content", null);
            if (!string.IsNullOrWhiteSpace(metaPrice) &&
                decimal.TryParse(metaPrice, NumberStyles.Any, CultureInfo.InvariantCulture, out var mp) &&
                mp > 0)
            {
                currentPrice = mp;
            }
        }

        // 4. DOM price nodes (modern WB data-testid, priceBlockFinalPrice, and legacy classes)
        if (currentPrice == 0)
        {
            var priceNodes = doc.DocumentNode.SelectNodes("//*[@data-testid='product-price-final'] | //*[contains(@class, 'priceBlockFinalPrice')] | //*[contains(@class, 'price-block__final-price')] | //*[contains(@class, 'red-price')] | //*[contains(@class, 'wallet-price')] | //ins[contains(@class, 'price')]");

            if (priceNodes is not null)
            {
                foreach (var node in priceNodes)
                {
                    var clean = Regex.Replace(HtmlEntity.DeEntitize(node.InnerText), @"[^\d]", "");
                    if (decimal.TryParse(clean, NumberStyles.Any, CultureInfo.InvariantCulture, out var p) && p > 0)
                    {
                        currentPrice = p;
                        break;
                    }
                }
            }
        }

        // 5. Original / crossed-out price
        if (originalPrice is null)
        {
            var crossedNodes = doc.DocumentNode.SelectNodes("//*[@data-testid='product-price-old'] | //*[contains(@class, 'priceBlockOldPrice')] | //*[contains(@class, 'price-block__old-price')] | //*[contains(@class, 'modifier_strikethrough')] | //*[contains(@style, 'line-through')] | //del | //s");
            if (crossedNodes is not null)
            {
                foreach (var node in crossedNodes)
                {
                    var clean = Regex.Replace(HtmlEntity.DeEntitize(node.InnerText), @"[^\d]", "");
                    if (decimal.TryParse(clean, NumberStyles.Any, CultureInfo.InvariantCulture, out var op) && op > currentPrice)
                    {
                        originalPrice = op;
                        break;
                    }
                }
            }
        }

        // 6. Stock status
        if (html.Contains("Товара нет в наличии", StringComparison.OrdinalIgnoreCase) ||
            html.Contains("Нет в наличии", StringComparison.OrdinalIgnoreCase) ||
            html.Contains("Закончился", StringComparison.OrdinalIgnoreCase) ||
            html.Contains("Узнать о поступлении", StringComparison.OrdinalIgnoreCase))
        {
            inStock = false;
        }
        else if (html.Contains("add-to-basket", StringComparison.OrdinalIgnoreCase) ||
                 html.Contains("buy-now", StringComparison.OrdinalIgnoreCase) ||
                 html.Contains("В корзину", StringComparison.OrdinalIgnoreCase) ||
                 html.Contains("Купить", StringComparison.OrdinalIgnoreCase) ||
                 currentPrice > 0)
        {
            inStock = true;
        }
    }

    private static string CleanPriceString(string raw)
    {
        var withoutSpaces = Regex.Replace(raw, @"[\s\u00a0\u2009\u202f]+", "");
        return Regex.Replace(withoutSpaces, @"[^\d,\.]", "").Replace(',', '.');
    }

    private static void AddMobileHeaders(HttpRequestMessage request)
    {
        request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (iPhone; CPU iPhone OS 17_4_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Mobile/15E148 Wildberries/6.6.0");
        request.Headers.Accept.ParseAdd("*/*");
        request.Headers.AcceptLanguage.ParseAdd("ru-RU,ru;q=0.9,en-US;q=0.8,en;q=0.7");
        request.Headers.TryAddWithoutValidation("Origin", "https://www.wildberries.ru");
        request.Headers.TryAddWithoutValidation("Referer", "https://www.wildberries.ru/");
    }
}
