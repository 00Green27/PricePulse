using System.Text.RegularExpressions;
using PricePulse.Core.Domain.Enums;

namespace PricePulse.Core.Scraping;

public partial class UrlResolver : IUrlResolver
{
    private readonly HttpClient _httpClient;

    [GeneratedRegex(@"/catalog/(?<sku>\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex WildberriesSkuRegex();

    [GeneratedRegex(@"product/(?:[^\s/?#]+-)?(?<sku>\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex OzonSkuRegex();

    [GeneratedRegex(@"(?:(?:product|card|models|offer)(?:(?:--|/)[^\s/?#]+)?/|[?&]sku=)(?<sku>\d+)", RegexOptions.IgnoreCase)]
    internal static partial Regex YandexMarketSkuRegex();

    public UrlResolver(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<ResolvedUrlInfo> ResolveAsync(string urlOrInput, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(urlOrInput);

        var currentUrl = urlOrInput.Trim();

        if (!currentUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !currentUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            currentUrl = "https://" + currentUrl;
        }

        currentUrl = await FollowRedirectsAsync(currentUrl, cancellationToken);

        if (!Uri.TryCreate(currentUrl, UriKind.Absolute, out var uri))
        {
            throw new ArgumentException($"Invalid URL: {currentUrl}", nameof(urlOrInput));
        }

        var host = uri.Host.ToLowerInvariant();

        if (host.Contains("wildberries.ru") || host.Equals("wb.ru", StringComparison.OrdinalIgnoreCase))
        {
            var match = WildberriesSkuRegex().Match(currentUrl);
            if (!match.Success)
            {
                throw new ArgumentException($"Cannot extract SKU from Wildberries URL: {currentUrl}", nameof(urlOrInput));
            }

            var sku = match.Groups["sku"].Value;
            var canonicalUrl = $"https://www.wildberries.ru/catalog/{sku}/detail.aspx";
            return new ResolvedUrlInfo(canonicalUrl, MarketplaceType.Wildberries, sku);
        }

        if (host.Contains("ozon.ru") || host.Contains("ozon.by") || host.Contains("ozon.kz") || host.Contains("ozon.com"))
        {
            var match = OzonSkuRegex().Match(currentUrl);
            if (!match.Success)
            {
                throw new ArgumentException($"Cannot extract SKU from Ozon URL: {currentUrl}", nameof(urlOrInput));
            }

            var sku = match.Groups["sku"].Value;
            var canonicalUrl = $"https://www.ozon.ru/product/{sku}/";
            return new ResolvedUrlInfo(canonicalUrl, MarketplaceType.Ozon, sku);
        }

        if (host.Contains("market.yandex.ru") || host.Contains("ya.cc"))
        {
            var match = YandexMarketSkuRegex().Match(currentUrl);
            if (!match.Success)
            {
                throw new ArgumentException($"Cannot extract SKU from Yandex Market URL: {currentUrl}", nameof(urlOrInput));
            }

            var sku = match.Groups["sku"].Value;
            var canonicalUrl = $"https://market.yandex.ru/card/-/{sku}";
            return new ResolvedUrlInfo(canonicalUrl, MarketplaceType.YandexMarket, sku);
        }

        throw new NotSupportedException($"Marketplace not supported for URL: {currentUrl}");
    }

    private async Task<string> FollowRedirectsAsync(string initialUrl, CancellationToken cancellationToken)
    {
        var currentUrl = initialUrl;
        const int maxRedirects = 5;

        for (var i = 0; i < maxRedirects; i++)
        {
            // Only probe redirects for known short-link patterns or unrecognized paths
            if (!IsLikelyShortUrl(currentUrl))
            {
                break;
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, currentUrl);
            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            if ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400 && response.Headers.Location is not null)
            {
                var targetUri = response.Headers.Location.IsAbsoluteUri
                    ? response.Headers.Location
                    : new Uri(new Uri(currentUrl), response.Headers.Location);

                currentUrl = targetUri.ToString();
            }
            else
            {
                break;
            }
        }

        return currentUrl;
    }

    private static bool IsLikelyShortUrl(string url)
    {
        return url.Contains("ozon.ru/t/", StringComparison.OrdinalIgnoreCase) ||
               url.Contains("market.yandex.ru/cc/", StringComparison.OrdinalIgnoreCase) ||
               url.Contains("ya.cc/", StringComparison.OrdinalIgnoreCase) ||
               url.Contains("clck.ru/", StringComparison.OrdinalIgnoreCase);
    }
}
