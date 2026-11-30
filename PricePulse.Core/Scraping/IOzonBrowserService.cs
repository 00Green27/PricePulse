namespace PricePulse.Core.Scraping;

public interface IBrowserService : IAsyncDisposable
{
    Task<string> GetPageHtmlAsync(string url, CancellationToken cancellationToken = default);
}

public interface IOzonBrowserService : IBrowserService
{
}
