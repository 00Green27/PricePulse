using System.Net;
using FluentAssertions;
using PricePulse.Core.Exceptions;
using PricePulse.Core.Scraping;

namespace PricePulse.Tests.Scraping;

public class YandexMarketScraperTests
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
    public async Task ScrapeAsync_HtmlWithNarrowNoBreakSpace_ParsesPriceCorrectly()
    {
        // 12\u202f990\u202f₽ and crossed out 18\u202f490,50\u202f₽
        const string html = """
        <!DOCTYPE html>
        <html>
        <head>
            <meta property="og:title" content="Умная колонка" />
        </head>
        <body>
            <div data-zone-name="price">
                <span data-auto="price-current">12\u202f990\u202f₽</span>
                <span data-auto="price-old" style="text-decoration: line-through">18\u202f490,50\u202f₽</span>
            </div>
        </body>
        </html>
        """;

        var httpClient = new HttpClient(new MockHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(html.Replace("\\u202f", "\u202f"))
        }));

        var scraper = new YandexMarketScraper(httpClient);
        var result = await scraper.ScrapeAsync("https://market.yandex.ru/card?sku=556677");

        result.Sku.Should().Be("556677");
        result.Title.Should().Be("Умная колонка");
        result.CurrentPrice.Should().Be(12990m);
        result.OriginalPrice.Should().Be(18490.50m);
        result.InStock.Should().BeTrue();
    }

    [Fact]
    public async Task ScrapeAsync_PreloadedStateJson_ExtractsPriceWhenDomLacksPriceNodes()
    {
        const string html = """
        <!DOCTYPE html>
        <html>
        <head>
            <title>Купить телевизор</title>
            <meta property="og:title" content="Телевизор 4K OLED" />
        </head>
        <body>
            <div>Описание товара</div>
            <script>
            window.__PRELOADED_STATE__ = {
                "product": {
                    "id": "112233",
                    "defaultOffer": {
                        "price": {
                            "value": 89990,
                            "beforeDiscount": 109990
                        }
                    }
                }
            };
            </script>
        </body>
        </html>
        """;

        var httpClient = new HttpClient(new MockHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(html)
        }));

        var scraper = new YandexMarketScraper(httpClient);
        var result = await scraper.ScrapeAsync("https://market.yandex.ru/product/112233");

        result.Sku.Should().Be("112233");
        result.Title.Should().Be("Телевизор 4K OLED");
        result.CurrentPrice.Should().Be(89990m);
        result.OriginalPrice.Should().Be(109990m);
        result.InStock.Should().BeTrue();
    }

    [Fact]
    public async Task ScrapeAsync_HtmlWithJsonLdAndYandexPay_ExtractsPricesAndStock()
    {
        const string html = """
        <!DOCTYPE html>
        <html>
        <head>
            <title>Кофемашина - купить на Яндекс Маркете</title>
            <meta property="og:title" content="Кофемашина DeLonghi Magnifica" />
            <meta property="og:image" content="https://avatars.mds.yandex.net/get-mpic/123/img.jpg/orig" />
            <script type="application/ld+json">
            {
                "@context": "https://schema.org",
                "@type": "Product",
                "name": "Кофемашина DeLonghi Magnifica",
                "image": "https://avatars.mds.yandex.net/get-mpic/123/img.jpg/orig",
                "offers": {
                    "@type": "Offer",
                    "price": "34990",
                    "priceCurrency": "RUB",
                    "availability": "https://schema.org/InStock"
                }
            }
            </script>
        </head>
        <body>
            <div data-zone-name="price">
                <span data-auto="snippet-price-current">32 990 ₽</span>
                <span>с Яндекс Пэй</span>
                <span data-auto="snippet-price-old" style="text-decoration: line-through">41 990 ₽</span>
            </div>
        </body>
        </html>
        """;

        var httpClient = new HttpClient(new MockHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(html)
        }));

        var scraper = new YandexMarketScraper(httpClient);
        var result = await scraper.ScrapeAsync("https://market.yandex.ru/product--kofemashina/10203040?sku=10203040");

        result.Sku.Should().Be("10203040");
        result.Title.Should().Be("Кофемашина DeLonghi Magnifica");
        result.CurrentPrice.Should().Be(32990m);
        result.OriginalPrice.Should().Be(41990m);
        result.InStock.Should().BeTrue();
        result.ImageUrl.Should().Be("https://avatars.mds.yandex.net/get-mpic/123/img.jpg/orig");
    }

    [Fact]
    public async Task ScrapeAsync_OutOfStockProduct_DetectsOutOfStock()
    {
        const string html = """
        <!DOCTYPE html>
        <html>
        <head>
            <meta property="og:title" content="Винтажный проигрыватель" />
            <script type="application/ld+json">
            {
                "@context": "https://schema.org",
                "@type": "Product",
                "name": "Винтажный проигрыватель",
                "offers": {
                    "@type": "Offer",
                    "price": "0",
                    "priceCurrency": "RUB",
                    "availability": "https://schema.org/OutOfStock"
                }
            }
            </script>
        </head>
        <body>
            <div>Нет в продаже</div>
        </body>
        </html>
        """;

        var httpClient = new HttpClient(new MockHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(html)
        }));

        var scraper = new YandexMarketScraper(httpClient);
        var result = await scraper.ScrapeAsync("https://market.yandex.ru/product/778899");

        result.Sku.Should().Be("778899");
        result.Title.Should().Be("Винтажный проигрыватель");
        result.InStock.Should().BeFalse();
    }

    [Fact]
    public async Task ScrapeAsync_SmartCaptcha_ThrowsMarketplaceUnavailableException()
    {
        const string captchaHtml = """
        <html>
        <head><title>Ой!</title></head>
        <body>
            <div id="SmartCaptcha">Подтвердите, что вы не робот</div>
        </body>
        </html>
        """;

        var httpClient = new HttpClient(new MockHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)
        {
            Content = new StringContent(captchaHtml)
        }));

        var scraper = new YandexMarketScraper(httpClient);
        var act = () => scraper.ScrapeAsync("10203040");

        var ex = await act.Should().ThrowAsync<MarketplaceUnavailableException>();
        ex.Which.StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task ScrapeAsync_NotFound_ThrowsProductNotFoundException()
    {
        var httpClient = new HttpClient(new MockHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = new StringContent("Product not found")
        }));

        var scraper = new YandexMarketScraper(httpClient);
        var act = () => scraper.ScrapeAsync("00000000");

        var ex = await act.Should().ThrowAsync<ProductNotFoundException>();
        ex.Which.Sku.Should().Be("00000000");
    }

    [Fact]
    public async Task ScrapeAsync_JsonLdNumericPrice_ExtractsTitleAndPrice()
    {
        const string html = """
        <!DOCTYPE html>
        <html>
        <head>
            <title>Яндекс Маркет</title>
            <script type="application/ld+json">
            {
                "@type": "Product",
                "name": "Протеиновые батончики CYBERMASS",
                "offers": {
                    "@type": "Offer",
                    "price": 462,
                    "priceCurrency": "RUB",
                    "availability": "https://schema.org/InStock"
                }
            }
            </script>
        </head>
        <body></body>
        </html>
        """;

        var httpClient = new HttpClient(new MockHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(html)
        }));

        var scraper = new YandexMarketScraper(httpClient);
        var result = await scraper.ScrapeAsync("https://market.yandex.ru/card/-/4463922634");

        result.Sku.Should().Be("4463922634");
        result.Title.Should().Be("Протеиновые батончики CYBERMASS");
        result.CurrentPrice.Should().Be(462m);
        result.InStock.Should().BeTrue();
    }

    [Fact]
    public async Task ScrapeAsync_IgnoresRecommendationAndPerUnitPrices()
    {
        const string html = """
        <!DOCTYPE html>
        <html>
        <head>
            <title>Пиво Балтика №0</title>
            <script type="application/ld+json">
            {
                "@type": "Product",
                "name": "Пиво Балтика №0, 24 шт",
                "offers": { "@type": "Offer", "price": 1629 }
            }
            </script>
        </head>
        <body>
            <div data-zone-name="price">
                <span data-auto="snippet-price-current">1 629 ₽</span>
                <span>68 ₽/шт</span>
            </div>
            <div data-zone-name="price">
                <a href="/card/other-beer/999999">
                    <span data-auto="snippet-price-current">1 303 ₽</span>
                </a>
            </div>
        </body>
        </html>
        """;

        var httpClient = new HttpClient(new MockHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(html)
        }));

        var scraper = new YandexMarketScraper(httpClient);
        var result = await scraper.ScrapeAsync("https://market.yandex.ru/card/-/103196271129");

        result.CurrentPrice.Should().Be(1629m);
    }
}
