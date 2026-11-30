using Microsoft.EntityFrameworkCore;
using PricePulse.Core.Data;
using PricePulse.Core.Domain.Entities;
using PricePulse.Core.Scraping;

namespace PricePulse.Core.Monitoring;

public class PriceMonitorService : IPriceMonitorService
{
    private readonly PricePulseDbContext _dbContext;
    private readonly IScraperFactory _scraperFactory;
    private readonly IRuleEvaluator _ruleEvaluator;
    private readonly IPriceAlertChannel _alertChannel;

    public PriceMonitorService(
        PricePulseDbContext dbContext,
        IScraperFactory scraperFactory,
        IRuleEvaluator ruleEvaluator,
        IPriceAlertChannel alertChannel)
    {
        _dbContext = dbContext;
        _scraperFactory = scraperFactory;
        _ruleEvaluator = ruleEvaluator;
        _alertChannel = alertChannel;
    }

    public async Task<bool> CheckProductAsync(Guid trackedItemId, CancellationToken cancellationToken = default)
    {
        var item = await _dbContext.TrackedItems
            .Include(i => i.NotificationRules)
            .FirstOrDefaultAsync(i => i.Id == trackedItemId, cancellationToken);

        if (item is null || !item.IsActive)
        {
            return false;
        }

        var scraper = _scraperFactory.GetScraper(item.Marketplace);
        var targetInput = !string.IsNullOrWhiteSpace(item.Url) ? item.Url : item.Sku;
        var scraped = await scraper.ScrapeAsync(targetInput, cancellationToken);

        var lastSnapshot = await _dbContext.PriceSnapshots
            .Where(s => s.TrackedItemId == item.Id)
            .OrderByDescending(s => s.RecordedAt)
            .FirstOrDefaultAsync(cancellationToken);

        var isPriceUnchanged = lastSnapshot is not null &&
                               lastSnapshot.Price == scraped.CurrentPrice &&
                               lastSnapshot.OriginalPrice == scraped.OriginalPrice &&
                               lastSnapshot.InStock == scraped.InStock;

        if (isPriceUnchanged)
        {
            item.LastCheckedAt = DateTimeOffset.UtcNow;
            await _dbContext.SaveChangesAsync(cancellationToken);
            return false;
        }

        var previousPrice = item.CurrentPrice;
        var previousInStock = item.InStock;

        item.CurrentPrice = scraped.CurrentPrice;
        item.OriginalPrice = scraped.OriginalPrice;
        item.InStock = scraped.InStock;
        item.LastCheckedAt = DateTimeOffset.UtcNow;

        if (string.IsNullOrWhiteSpace(item.Title) && !string.IsNullOrWhiteSpace(scraped.Title))
        {
            item.Title = scraped.Title;
        }

        if (string.IsNullOrWhiteSpace(item.ImageUrl) && !string.IsNullOrWhiteSpace(scraped.ImageUrl))
        {
            item.ImageUrl = scraped.ImageUrl;
        }

        var snapshot = new PriceSnapshot
        {
            Id = Guid.NewGuid(),
            TrackedItemId = item.Id,
            Price = scraped.CurrentPrice,
            OriginalPrice = scraped.OriginalPrice,
            InStock = scraped.InStock,
            RawJson = scraped.RawData,
            RecordedAt = DateTimeOffset.UtcNow
        };

        _dbContext.PriceSnapshots.Add(snapshot);

        foreach (var rule in item.NotificationRules.Where(r => r.IsActive))
        {
            var evaluation = _ruleEvaluator.Evaluate(rule, previousPrice, scraped.CurrentPrice, previousInStock, scraped.InStock);
            if (evaluation.ShouldTrigger)
            {
                var alertEvent = new PriceAlertEvent(
                    item.Id,
                    item.UserId,
                    item.Title,
                    item.Url,
                    previousPrice,
                    scraped.CurrentPrice,
                    scraped.OriginalPrice,
                    scraped.InStock,
                    evaluation.Reason!
                );

                await _alertChannel.PublishAsync(alertEvent, cancellationToken);
            }
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<int> CheckAllDueAsync(TimeSpan interval, CancellationToken cancellationToken = default)
    {
        var cutoff = DateTimeOffset.UtcNow - interval;

        var dueItemIds = await _dbContext.TrackedItems
            .Where(i => i.IsActive && (i.LastCheckedAt == null || i.LastCheckedAt <= cutoff))
            .Select(i => i.Id)
            .ToListAsync(cancellationToken);

        var processedCount = 0;

        foreach (var itemId in dueItemIds)
        {
            try
            {
                await CheckProductAsync(itemId, cancellationToken);
                processedCount++;
            }
            catch
            {
                // Continue with remaining items if an individual scrape fails
            }
        }

        return processedCount;
    }
}
