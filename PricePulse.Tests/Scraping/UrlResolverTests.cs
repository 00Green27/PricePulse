using System.Net;
using FluentAssertions;
using PricePulse.Core.Domain.Enums;
using PricePulse.Core.Scraping;

namespace PricePulse.Tests.Scraping;

public class UrlResolverTests
{
    private sealed class MockRedirectHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, (HttpStatusCode StatusCode, string? Location)> _routes;

        public MockRedirectHandler(Dictionary<string, (HttpStatusCode, string?)> routes)
        {
            _routes = routes;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri?.ToString() ?? string.Empty;

            if (_routes.TryGetValue(uri, out var route))
            {
                var response = new HttpResponseMessage(route.StatusCode);
                if (route.Location is not null)
                {
                    response.Headers.Location = new Uri(route.Location);
                }
                return Task.FromResult(response);
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    [Theory]
    [InlineData("https://www.wildberries.ru/catalog/12345678/detail.aspx?targetUrl=GP", "12345678", "https://www.wildberries.ru/catalog/12345678/detail.aspx")]
    [InlineData("https://wb.ru/catalog/87654321/detail.aspx", "87654321", "https://www.wildberries.ru/catalog/87654321/detail.aspx")]
    public async Task ResolveAsync_WildberriesUrl_ResolvesCorrectly(string inputUrl, string expectedSku, string expectedCanonical)
    {
        var httpClient = new HttpClient(new MockRedirectHandler([]));
        var resolver = new UrlResolver(httpClient);

        var result = await resolver.ResolveAsync(inputUrl);

        result.Marketplace.Should().Be(MarketplaceType.Wildberries);
        result.Sku.Should().Be(expectedSku);
        result.CanonicalUrl.Should().Be(expectedCanonical);
    }

    [Theory]
    [InlineData("https://www.ozon.ru/product/smartfon-apple-iphone-15-128-gb-123456789/?utm_source=google&cpa=1", "123456789", "https://www.ozon.ru/product/123456789/")]
    [InlineData("https://ozon.by/product/super-tovar-987654321/", "987654321", "https://www.ozon.ru/product/987654321/")]
    [InlineData("https://www.ozon.ru/product/555444333/", "555444333", "https://www.ozon.ru/product/555444333/")]
    public async Task ResolveAsync_OzonUrl_ResolvesCorrectly(string inputUrl, string expectedSku, string expectedCanonical)
    {
        var httpClient = new HttpClient(new MockRedirectHandler([]));
        var resolver = new UrlResolver(httpClient);

        var result = await resolver.ResolveAsync(inputUrl);

        result.Marketplace.Should().Be(MarketplaceType.Ozon);
        result.Sku.Should().Be(expectedSku);
        result.CanonicalUrl.Should().Be(expectedCanonical);
    }

    [Theory]
    [InlineData("https://market.yandex.ru/product--naushniki-sony/1778945621?sku=1778945621&cpa=1", "1778945621", "https://market.yandex.ru/card/-/1778945621")]
    [InlineData("https://market.yandex.ru/product/9988776655?track=menu", "9988776655", "https://market.yandex.ru/card/-/9988776655")]
    [InlineData("https://market.yandex.ru/card?sku=10203040&cpa=1", "10203040", "https://market.yandex.ru/card/-/10203040")]
    [InlineData("https://market.yandex.ru/card/55443322", "55443322", "https://market.yandex.ru/card/-/55443322")]
    [InlineData("https://market.yandex.ru/card/proteinovyye-batonchiki-bez-sakhara-protein-bar/4463922634?ogV=405&cpa=1", "4463922634", "https://market.yandex.ru/card/-/4463922634")]
    [InlineData("https://market.yandex.ru/models/11223344", "11223344", "https://market.yandex.ru/card/-/11223344")]
    [InlineData("https://market.yandex.ru/offer/99881122", "99881122", "https://market.yandex.ru/card/-/99881122")]
    public async Task ResolveAsync_YandexMarketUrl_ResolvesCorrectly(string inputUrl, string expectedSku, string expectedCanonical)
    {
        var httpClient = new HttpClient(new MockRedirectHandler([]));
        var resolver = new UrlResolver(httpClient);

        var result = await resolver.ResolveAsync(inputUrl);

        result.Marketplace.Should().Be(MarketplaceType.YandexMarket);
        result.Sku.Should().Be(expectedSku);
        result.CanonicalUrl.Should().Be(expectedCanonical);
    }

    [Fact]
    public async Task ResolveAsync_OzonShortUrl_FollowsRedirectAndResolves()
    {
        var routes = new Dictionary<string, (HttpStatusCode, string?)>
        {
            ["https://ozon.ru/t/AbCd12"] = (HttpStatusCode.MovedPermanently, "https://www.ozon.ru/product/naushniki-pro-1122334455/?utm_medium=share")
        };

        var httpClient = new HttpClient(new MockRedirectHandler(routes));
        var resolver = new UrlResolver(httpClient);

        var result = await resolver.ResolveAsync("https://ozon.ru/t/AbCd12");

        result.Marketplace.Should().Be(MarketplaceType.Ozon);
        result.Sku.Should().Be("1122334455");
        result.CanonicalUrl.Should().Be("https://www.ozon.ru/product/1122334455/");
    }

    [Fact]
    public async Task ResolveAsync_YandexShortUrl_FollowsRedirectAndResolves()
    {
        var routes = new Dictionary<string, (HttpStatusCode, string?)>
        {
            ["https://market.yandex.ru/cc/xYz123"] = (HttpStatusCode.Found, "https://market.yandex.ru/product--chasy/7766554433?cpa=1")
        };

        var httpClient = new HttpClient(new MockRedirectHandler(routes));
        var resolver = new UrlResolver(httpClient);

        var result = await resolver.ResolveAsync("https://market.yandex.ru/cc/xYz123");

        result.Marketplace.Should().Be(MarketplaceType.YandexMarket);
        result.Sku.Should().Be("7766554433");
        result.CanonicalUrl.Should().Be("https://market.yandex.ru/card/-/7766554433");
    }

    [Fact]
    public async Task ResolveAsync_UnsupportedDomain_ThrowsNotSupportedException()
    {
        var httpClient = new HttpClient(new MockRedirectHandler([]));
        var resolver = new UrlResolver(httpClient);

        var act = () => resolver.ResolveAsync("https://aliexpress.ru/item/100500123.html");

        await act.Should().ThrowAsync<NotSupportedException>();
    }
}
