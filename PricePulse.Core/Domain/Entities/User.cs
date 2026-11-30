namespace PricePulse.Core.Domain.Entities;

public class User
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string? Email { get; set; }
    public long? TelegramChatId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public List<TrackedItem> TrackedItems { get; set; } = [];
    public List<AlertHistory> AlertHistories { get; set; } = [];
}
