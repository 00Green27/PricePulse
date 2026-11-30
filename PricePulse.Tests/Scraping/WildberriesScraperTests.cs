using System.Net;
using FluentAssertions;
using PricePulse.Core.Exceptions;
using PricePulse.Core.Scraping;

namespace PricePulse.Tests.Scraping;

public class WildberriesScraperTests
{
    private sealed class MockHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

        public MockHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(_handler(request));
        }
    }

    [Fact]
    public void GetBasketNumber_CalculatesCorrectBasket()
    {
        WildberriesScraper.GetBasketNumber(12_345_678).Should().Be(1);
        WildberriesScraper.GetBasketNumber(250_000_000).Should().Be(16);
        WildberriesScraper.GetBasketNumber(1263735857).Should().Be(44);
    }

    [Fact]
    public void BuildCardJsonUrl_ConstructsExpectedCdnUrl()
    {
        var url = WildberriesScraper.BuildCardJsonUrl(12_345_678);
        url.Should().Be("https://basket-01.wbbasket.ru/vol123/part12345/12345678/info/ru/card.json");

        var urlHigh = WildberriesScraper.BuildCardJsonUrl(1263735857);
        urlHigh.Should().Be("https://basket-44.wbbasket.ru/vol12637/part1263735/1263735857/info/ru/card.json");
    }

    [Fact]
    public async Task ScrapeAsync_ValidProduct_ExtractsPriceAndAvailability()
    {
        const string cardJsonResponse = """
        {
            "imt_id": 12345678,
            "nm_id": 12345678,
            "imt_name": "Беспроводные наушники Pro",
            "subj_name": "Наушники"
        }
        """;

        const string cardDetailResponse = """
        {
            "data": {
                "products": [
                    {
                        "id": 12345678,
                        "name": "Беспроводные наушники Pro",
                        "salePriceU": 2599000,
                        "priceU": 3199000,
                        "totalQuantity": 15,
                        "sizes": [
                            {
                                "name": "",
                                "stocks": [
                                    { "wh": 1, "qty": 10 }
                                ]
                            }
                        ]
                    }
                ]
            }
        }
        """;

        var httpClient = new HttpClient(new MockHttpHandler(req =>
        {
            req.Headers.UserAgent.ToString().Should().Contain("iPhone");
            var uri = req.RequestUri?.ToString() ?? string.Empty;
            if (uri.Contains("card.json"))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(cardJsonResponse)
                };
            }
            if (uri.Contains("detail"))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(cardDetailResponse)
                };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var scraper = new WildberriesScraper(httpClient);
        var result = await scraper.ScrapeAsync("https://www.wildberries.ru/catalog/12345678/detail.aspx");

        result.Sku.Should().Be("12345678");
        result.Title.Should().Be("Беспроводные наушники Pro");
        result.CurrentPrice.Should().Be(25990m);
        result.OriginalPrice.Should().Be(31990m);
        result.InStock.Should().BeTrue();
        result.ImageUrl.Should().Be("https://basket-01.wbbasket.ru/vol123/part12345/12345678/images/big/1.webp");
    }

    [Fact]
    public async Task ScrapeAsync_TotalQuantityGreaterThanZeroWithEmptyStocks_MarksInStockTrue()
    {
        const string cardDetailResponse = """
        {
            "data": {
                "products": [
                    {
                        "id": 998877,
                        "name": "Футболка оверсайз",
                        "salePriceU": 150000,
                        "priceU": 300000,
                        "totalQuantity": 42,
                        "sizes": [
                            {
                                "name": "M",
                                "stocks": []
                            }
                        ]
                    }
                ]
            }
        }
        """;

        var httpClient = new HttpClient(new MockHttpHandler(req =>
        {
            var uri = req.RequestUri?.ToString() ?? string.Empty;
            if (uri.Contains("detail"))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(cardDetailResponse)
                };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var scraper = new WildberriesScraper(httpClient);
        var result = await scraper.ScrapeAsync("998877");

        result.Sku.Should().Be("998877");
        result.InStock.Should().BeTrue();
        result.CurrentPrice.Should().Be(1500m);
    }

    [Fact]
    public async Task ScrapeAsync_OutOfStockProduct_ReturnsInStockFalse()
    {
        const string cardJsonResponse = """
        {
            "imt_name": "Товар распродан"
        }
        """;

        const string cardDetailResponse = """
        {
            "data": {
                "products": [
                    {
                        "id": 88776655,
                        "name": "Товар распродан",
                        "salePriceU": 99900,
                        "priceU": 150000,
                        "totalQuantity": 0,
                        "sizes": [
                            {
                                "name": "",
                                "stocks": []
                            }
                        ]
                    }
                ]
            }
        }
        """;

        var httpClient = new HttpClient(new MockHttpHandler(req =>
        {
            var uri = req.RequestUri?.ToString() ?? string.Empty;
            if (uri.Contains("card.json"))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(cardJsonResponse)
                };
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(cardDetailResponse)
            };
        }));

        var scraper = new WildberriesScraper(httpClient);
        var result = await scraper.ScrapeAsync("88776655");

        result.Sku.Should().Be("88776655");
        result.InStock.Should().BeFalse();
        result.CurrentPrice.Should().Be(999m);
        result.OriginalPrice.Should().Be(1500m);
    }

    [Fact]
    public async Task ScrapeAsync_WhenDetailReturns403_FallsBackToPriceHistoryAndSucceeds()
    {
        const string cardJsonResponse = """
        {
            "imt_id": 244153829,
            "nm_id": 134046735,
            "imt_name": "Швабра с отжимом и ведром 8 литров"
        }
        """;

        const string priceHistoryResponse = """
        [
            { "dt": 1783209600, "price": { "RUB": 73063 } },
            { "dt": 1789257600, "price": { "RUB": 109322 } },
            { "dt": 1789862400, "price": { "RUB": 98150 } }
        ]
        """;

        var httpClient = new HttpClient(new MockHttpHandler(req =>
        {
            var uri = req.RequestUri?.ToString() ?? string.Empty;
            if (uri.Contains("card.json"))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(cardJsonResponse)
                };
            }
            if (uri.Contains("price-history.json"))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(priceHistoryResponse)
                };
            }
            if (uri.Contains("detail"))
            {
                // detail endpoint blocked by WBaas
                return new HttpResponseMessage(HttpStatusCode.Forbidden)
                {
                    Content = new StringContent("WBaas block")
                };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var scraper = new WildberriesScraper(httpClient);
        var result = await scraper.ScrapeAsync("134046735");

        result.Sku.Should().Be("134046735");
        result.Title.Should().Be("Швабра с отжимом и ведром 8 литров");
        result.CurrentPrice.Should().Be(981.50m);
        result.OriginalPrice.Should().Be(1093.22m);
        result.InStock.Should().BeTrue();
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task ScrapeAsync_WhenWbaasBlocks_ThrowsMarketplaceUnavailableException(HttpStatusCode status)
    {
        var httpClient = new HttpClient(new MockHttpHandler(_ => new HttpResponseMessage(status)
        {
            Content = new StringContent("WBaas block")
        }));

        var scraper = new WildberriesScraper(httpClient);
        var act = () => scraper.ScrapeAsync("12345678");

        var ex = await act.Should().ThrowAsync<MarketplaceUnavailableException>();
        ex.Which.StatusCode.Should().Be((int)status);
    }

    [Fact]
    public async Task ScrapeAsync_NetworkOrSslFailure_ThrowsMarketplaceUnavailableException()
    {
        var httpClient = new HttpClient(new MockHttpHandler(_ => throw new HttpRequestException("The SSL connection could not be established")));

        var scraper = new WildberriesScraper(httpClient);
        var act = () => scraper.ScrapeAsync("12345678");

        var ex = await act.Should().ThrowAsync<MarketplaceUnavailableException>();
        ex.Which.Message.Should().Contain("защищенное соединение");
    }

    [Fact]
    public async Task ScrapeAsync_EmptyProductsList_ThrowsProductNotFoundException()
    {
        const string emptyProductsResponse = """
        {
            "data": {
                "products": []
            }
        }
        """;

        var httpClient = new HttpClient(new MockHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(emptyProductsResponse)
        }));

        var scraper = new WildberriesScraper(httpClient);
        var act = () => scraper.ScrapeAsync("999999999");

        var ex = await act.Should().ThrowAsync<ProductNotFoundException>();
        ex.Which.Sku.Should().Be("999999999");
    }

    private sealed class MockBrowserService : IBrowserService
    {
        private readonly Func<string, Task<string>> _handler;

        public MockBrowserService(Func<string, Task<string>> handler)
        {
            _handler = handler;
        }

        public Task<string> GetPageHtmlAsync(string url, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return _handler(url);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task ScrapeAsync_WhenDetailReturns403AndBrowserServiceAvailable_ExtractsPriceFromBrowserAndSucceeds()
    {
        const string cardJsonResponse = """
        {
            "imt_id": 3103409587,
            "nm_id": 1263735857,
            "imt_name": "Кофемашина автоматическая рожковая с капучинатором"
        }
        """;

        const string browserHtml = """
        <!DOCTYPE html>
        <html>
        <head>
            <title>Кофемашина автоматическая рожковая с капучинатором - купить на Wildberries</title>
        </head>
        <body>
            <h1 class="product-page__title">Кофемашина автоматическая рожковая с капучинатором</h1>
            <div class="price-block">
                <ins class="price-block__final-price">24 990 ₽</ins>
                <del class="price-block__old-price">29 990 ₽</del>
            </div>
            <button class="btn-main">Добавить в корзину</button>
        </body>
        </html>
        """;

        var httpClient = new HttpClient(new MockHttpHandler(req =>
        {
            var uri = req.RequestUri?.ToString() ?? string.Empty;
            if (uri.Contains("card.json"))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(cardJsonResponse)
                };
            }
            if (uri.Contains("price-history.json"))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
            if (uri.Contains("detail"))
            {
                return new HttpResponseMessage(HttpStatusCode.Forbidden)
                {
                    Content = new StringContent("WBaas block (HTTP 403)")
                };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var browserService = new MockBrowserService(url =>
        {
            url.Should().Contain("1263735857");
            return Task.FromResult(browserHtml);
        });

        var scraper = new WildberriesScraper(httpClient, browserService);
        var result = await scraper.ScrapeAsync("1263735857");

        result.Sku.Should().Be("1263735857");
        result.Title.Should().Be("Кофемашина автоматическая рожковая с капучинатором");
        result.CurrentPrice.Should().Be(24990m);
        result.OriginalPrice.Should().Be(29990m);
        result.InStock.Should().BeTrue();
        result.ImageUrl.Should().Be("https://basket-44.wbbasket.ru/vol12637/part1263735/1263735857/images/big/1.webp");
    }

    [Fact]
    public async Task ScrapeAsync_WhenDetailReturns403AndBrowserServiceReturnsModernWbDom_ExtractsPriceCorrectly()
    {
        const string browserHtml = """
        <!DOCTYPE html>
        <html>
        <head>
            <title>Кофемашина - купить на Wildberries</title>
        </head>
        <body>
            <h2 class="productTitle--ktP8Z" data-testid="product-title">Кофемашина автоматическая рожковая</h2>
            <div>
                <span class="priceBlockFinalPrice--yEKcc" data-testid="product-price-final">9&nbsp;082&nbsp;₽</span>
                <span class="priceBlockOldPrice--WPpN1" data-testid="product-price-old">60&nbsp;429&nbsp;₽</span>
            </div>
            <button data-testid="add-to-basket-button">Добавить в корзину</button>
        </body>
        </html>
        """;

        var httpClient = new HttpClient(new MockHttpHandler(req =>
        {
            var uri = req.RequestUri?.ToString() ?? string.Empty;
            if (uri.Contains("card.json") || uri.Contains("price-history.json"))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
            if (uri.Contains("detail"))
            {
                return new HttpResponseMessage(HttpStatusCode.Forbidden);
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var browserService = new MockBrowserService(_ => Task.FromResult(browserHtml));

        var scraper = new WildberriesScraper(httpClient, browserService);
        var result = await scraper.ScrapeAsync("1263735857");

        result.Sku.Should().Be("1263735857");
        result.Title.Should().Be("Кофемашина автоматическая рожковая");
        result.CurrentPrice.Should().Be(9082m);
        result.OriginalPrice.Should().Be(60429m);
        result.InStock.Should().BeTrue();
    }

    [Fact]
    public async Task ScrapeAsync_WhenDetailReturns403AndBrowserServiceReturnsJsonLd_ExtractsPriceCorrectly()
    {
        const string browserHtml = """
        <!DOCTYPE html>
        <html>
        <head>
            <script type="application/ld+json">
            {
                "@context": "https://schema.org",
                "@type": "Product",
                "name": "Кофемашина рожковая",
                "offers": {
                    "@type": "Offer",
                    "price": "19500",
                    "priceCurrency": "RUB",
                    "availability": "https://schema.org/InStock"
                }
            }
            </script>
        </head>
        <body>
            <h1>Кофемашина рожковая</h1>
        </body>
        </html>
        """;

        var httpClient = new HttpClient(new MockHttpHandler(req =>
        {
            var uri = req.RequestUri?.ToString() ?? string.Empty;
            if (uri.Contains("card.json") || uri.Contains("price-history.json"))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
            if (uri.Contains("detail"))
            {
                return new HttpResponseMessage(HttpStatusCode.Forbidden);
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var browserService = new MockBrowserService(_ => Task.FromResult(browserHtml));

        var scraper = new WildberriesScraper(httpClient, browserService);
        var result = await scraper.ScrapeAsync("1263735857");

        result.Sku.Should().Be("1263735857");
        result.Title.Should().Be("Кофемашина рожковая");
        result.CurrentPrice.Should().Be(19500m);
        result.InStock.Should().BeTrue();
    }
}
