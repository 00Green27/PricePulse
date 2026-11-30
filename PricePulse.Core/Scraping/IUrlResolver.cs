namespace PricePulse.Core.Scraping;

public interface IUrlResolver
{
    Task<ResolvedUrlInfo> ResolveAsync(string urlOrInput, CancellationToken cancellationToken = default);
}
