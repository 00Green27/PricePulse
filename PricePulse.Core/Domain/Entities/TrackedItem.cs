using PricePulse.Core.Domain.Enums;

namespace PricePulse.Core.Domain.Entities;

public class TrackedItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public User? User { get; set; }

    public string Title { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string CanonicalUrl { get; set; } = string.Empty;
    public MarketplaceType Marketplace { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }

    public decimal CurrentPrice { get; set; }
    public decimal? OriginalPrice { get; set; }
    public bool InStock { get; set; } = true;
    public bool IsActive { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastCheckedAt { get; set; }

    public List<PriceSnapshot> Snapshots { get; set; } = [];
    public List<NotificationRule> NotificationRules { get; set; } = [];
    public List<AlertHistory> AlertHistories { get; set; } = [];
}
