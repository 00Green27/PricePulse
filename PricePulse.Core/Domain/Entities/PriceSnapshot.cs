namespace PricePulse.Core.Domain.Entities;

public class PriceSnapshot
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TrackedItemId { get; set; }
    public TrackedItem? TrackedItem { get; set; }

    public decimal Price { get; set; }
    public decimal? OriginalPrice { get; set; }
    public bool InStock { get; set; } = true;
    public string? RawJson { get; set; }
    public DateTimeOffset RecordedAt { get; set; } = DateTimeOffset.UtcNow;
}
