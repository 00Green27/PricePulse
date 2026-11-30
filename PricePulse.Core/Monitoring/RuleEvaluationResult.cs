namespace PricePulse.Core.Monitoring;

public record RuleEvaluationResult(
    bool ShouldTrigger,
    string? Reason = null
);
