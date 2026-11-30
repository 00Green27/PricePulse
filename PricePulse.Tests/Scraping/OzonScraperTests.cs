using FluentAssertions;
using PricePulse.Core.Exceptions;
using PricePulse.Core.Scraping;

namespace PricePulse.Tests.Scraping;

public class OzonScraperTests
{
    private sealed class MockBrowserService : IOzonBrowserService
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
    public async Task ScrapeAsync_HtmlWithJsonLd_ExtractsProductInfo()
    {
        const string html = """
        <!DOCTYPE html>
        <html>
        <head>
            <title>Купить Смартфон Ozon</title>
            <meta property="og:title" content="Смартфон X100 256GB" />
            <meta property="og:image" content="https://cdn1.ozone.ru/s3/multimedia/100.jpg" />
            <script type="application/ld+json">
            {
                "@context": "https://schema.org",
                "@type": "Product",
                "name": "Смартфон X100 256GB",
                "image": "https://cdn1.ozone.ru/s3/multimedia/100.jpg",
                "sku": "987654321",
                "offers": {
                    "@type": "Offer",
                    "price": "18990",
                    "priceCurrency": "RUB",
                    "availability": "https://schema.org/InStock"
                }
            }
            </script>
        </head>
        <body>
            <div data-widget="webPrice">
                <span style="color: green">17 990 ₽</span>
                <span>c Ozon Картой</span>
                <span>18 990 ₽</span>
                <span style="text-decoration: line-through">24 990 ₽</span>
            </div>
        </body>
        </html>
        """;

        var browserService = new MockBrowserService(url =>
        {
            url.Should().Contain("987654321");
            return Task.FromResult(html);
        });

        var scraper = new OzonScraper(browserService);
        var result = await scraper.ScrapeAsync("https://www.ozon.ru/product/smartfon-x100-256gb-987654321/");

        result.Sku.Should().Be("987654321");
        result.Title.Should().Be("Смартфон X100 256GB");
        result.CurrentPrice.Should().Be(17990m);
        result.OriginalPrice.Should().Be(24990m);
        result.InStock.Should().BeTrue();
        result.ImageUrl.Should().Be("https://cdn1.ozone.ru/s3/multimedia/100.jpg");
    }

    [Fact]
    public async Task ScrapeAsync_OutOfStockProduct_MarksInStockFalse()
    {
        const string html = """
        <!DOCTYPE html>
        <html>
        <head>
            <meta property="og:title" content="Книга Раритетная" />
            <script type="application/ld+json">
            {
                "@context": "https://schema.org",
                "@type": "Product",
                "name": "Книга Раритетная",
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
            <div>Товар закончился</div>
        </body>
        </html>
        """;

        var browserService = new MockBrowserService(_ => Task.FromResult(html));

        var scraper = new OzonScraper(browserService);
        var result = await scraper.ScrapeAsync("https://www.ozon.ru/product/11223344/");

        result.Sku.Should().Be("11223344");
        result.Title.Should().Be("Книга Раритетная");
        result.InStock.Should().BeFalse();
    }

    [Fact]
    public async Task ScrapeAsync_AntibotChallenge_ThrowsMarketplaceUnavailableException()
    {
        const string challengeHtml = """
        <html>
        <head><title>Доступ ограничен</title></head>
        <body>
            <div id="challenge-platform">Проверка браузера перед переходом на ozon.ru</div>
        </body>
        </html>
        """;

        var browserService = new MockBrowserService(_ => Task.FromResult(challengeHtml));

        var scraper = new OzonScraper(browserService);
        var act = () => scraper.ScrapeAsync("123456789");

        await act.Should().ThrowAsync<MarketplaceUnavailableException>();
    }

    [Fact]
    public async Task ScrapeAsync_OzonAbtChallengeNoConnection_ThrowsMarketplaceUnavailableException()
    {
        const string challengeHtml = """
        <!DOCTYPE html><html lang="ru"><head>
          <title>Похоже, нет соединения</title>
          <link rel="stylesheet" href="https://cdn2.ozone.ru/s3/abt-challenge/style_v49_5.css">
        </head>
        <body>
          <span class="subtitle">Нам нужно убедиться, что вы не робот.</span>
          <div class="title">Похоже, нет&nbsp;соединения</div>
          <div class="sign">Выключите VPN, перезагрузите роутер или&nbsp;подключитесь к&nbsp;другой сети</div>
        </body>
        </html>
        """;

        var browserService = new MockBrowserService(_ => Task.FromResult(challengeHtml));

        var scraper = new OzonScraper(browserService);
        var act = () => scraper.ScrapeAsync("1598243015");

        await act.Should().ThrowAsync<MarketplaceUnavailableException>()
            .WithMessage("*Antibot Challenge*");
    }

    [Theory]
    [InlineData("<html><head><title>Похоже, нет&#160;соединения</title></head></html>")]
    [InlineData("<html><head><title>Похоже,\u00a0нет\u00a0соединения</title></head></html>")]
    public async Task ScrapeAsync_OzonNoConnectionVariants_ThrowsMarketplaceUnavailableException(string challengeHtml)
    {
        var browserService = new MockBrowserService(_ => Task.FromResult(challengeHtml));

        var scraper = new OzonScraper(browserService);
        var act = () => scraper.ScrapeAsync("1598243015");

        await act.Should().ThrowAsync<MarketplaceUnavailableException>()
            .WithMessage("*Antibot Challenge*");
    }

    [Fact]
    public async Task ScrapeAsync_PageNotFound_ThrowsProductNotFoundException()
    {
        const string notFoundHtml = """
        <html>
        <head><title>Страница не найдена</title></head>
        <body>
            <h1>Такой страницы не существует</h1>
        </body>
        </html>
        """;

        var browserService = new MockBrowserService(_ => Task.FromResult(notFoundHtml));

        var scraper = new OzonScraper(browserService);
        var act = () => scraper.ScrapeAsync("555444333");

        var ex = await act.Should().ThrowAsync<ProductNotFoundException>();
        ex.Which.Sku.Should().Be("555444333");
    }

    [Fact]
    public async Task ScrapeAsync_Timeout_PropagatesTimeoutException()
    {
        var browserService = new MockBrowserService(_ => throw new TimeoutException("Browser timed out"));

        var scraper = new OzonScraper(browserService);
        var act = () => scraper.ScrapeAsync("99887766");

        await act.Should().ThrowAsync<TimeoutException>();
    }

    [Fact]
    public async Task ScrapeAsync_UnitPriceAndOutOfStockStringsInScript_IgnoresThem()
    {
        const string html = """
        <!DOCTYPE html>
        <html>
        <head>
            <script type="application/ld+json">
            {
                "@context": "https://schema.org",
                "@type": "Product",
                "name": "Протеиновые батончики 12 шт",
                "offers": {
                    "@type": "Offer",
                    "price": "1724",
                    "priceCurrency": "RUB",
                    "availability": "https://schema.org/InStock"
                }
            }
            </script>
            <script>
                window.__STATE__ = {"textProductEnded":"Товар закончился","notAvailableText":"Нет в наличии"};
            </script>
        </head>
        <body>
            <div data-state="{&quot;notAvailableText&quot;:&quot;Нет в наличии&quot;}" data-widget="webPrice">
                <span class="tsHeadline600Large">1&#8201;552&#8201;₽</span>
                <span class="pdp_j4b tsHeadline500Medium">1&#8201;724&#8201;₽</span>
                <span class="pdp_jb4 tsBody400Small">2&#8201;784&#8201;₽</span>
                <div class="pdp_bj3 tsBody400Small">130&#8201;₽ за 1 шт</div>
            </div>
        </body>
        </html>
        """;

        var browserService = new MockBrowserService(_ => Task.FromResult(html));
        var scraper = new OzonScraper(browserService);

        var result = await scraper.ScrapeAsync("https://www.ozon.ru/product/4774568979/");

        result.InStock.Should().BeTrue();
        result.CurrentPrice.Should().Be(1552m);
        result.OriginalPrice.Should().Be(2784m);
    }
}
