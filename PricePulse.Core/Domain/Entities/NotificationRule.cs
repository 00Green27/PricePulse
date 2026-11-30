namespace PricePulse.Core.Domain.Entities;

public class NotificationRule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TrackedItemId { get; set; }
    public TrackedItem? TrackedItem { get; set; }

    public decimal? TargetPrice { get; set; }
    public decimal? PercentDropThreshold { get; set; }
    public bool NotifyOnInStock { get; set; } = true;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
