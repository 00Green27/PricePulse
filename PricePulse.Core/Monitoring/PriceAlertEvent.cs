namespace PricePulse.Core.Monitoring;

public record PriceAlertEvent(
    Guid TrackedItemId,
    Guid UserId,
    string ProductTitle,
    string ProductUrl,
    decimal PreviousPrice,
    decimal NewPrice,
    decimal? OriginalPrice,
    bool InStock,
    string TriggerReason
);
