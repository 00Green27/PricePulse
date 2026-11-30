namespace PricePulse.Core.Domain.Entities;

public class AlertHistory
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TrackedItemId { get; set; }
    public TrackedItem? TrackedItem { get; set; }

    public Guid UserId { get; set; }
    public User? User { get; set; }

    public decimal TriggeredPrice { get; set; }
    public string Message { get; set; } = string.Empty;
    public string Channel { get; set; } = "Telegram";
    public bool IsSuccessful { get; set; } = true;
    public DateTimeOffset SentAt { get; set; } = DateTimeOffset.UtcNow;
}
