using PricePulse.Core.Domain.Entities;

namespace PricePulse.Core.Monitoring;

public class RuleEvaluator : IRuleEvaluator
{
    public RuleEvaluationResult Evaluate(
        NotificationRule rule,
        decimal previousPrice,
        decimal newPrice,
        bool previousInStock,
        bool newInStock)
    {
        if (!rule.IsActive)
        {
            return new RuleEvaluationResult(false);
        }

        // 1. Item back in stock
        if (rule.NotifyOnInStock && !previousInStock && newInStock)
        {
            return new RuleEvaluationResult(true, "Товар снова в наличии!");
        }

        // If currently out of stock, do not trigger price drops
        if (!newInStock)
        {
            return new RuleEvaluationResult(false);
        }

        // 2. Price dropped to or below target price
        if (rule.TargetPrice.HasValue && newPrice <= rule.TargetPrice.Value)
        {
            if (previousPrice > rule.TargetPrice.Value || previousPrice == 0)
            {
                return new RuleEvaluationResult(
                    true,
                    $"Целевая цена достигнута: {newPrice:N0} ₽ (цель: {rule.TargetPrice.Value:N0} ₽)");
            }
        }

        // 3. Percent drop threshold
        if (rule.PercentDropThreshold.HasValue && previousPrice > 0 && newPrice < previousPrice)
        {
            var dropPercent = ((previousPrice - newPrice) / previousPrice) * 100m;
            if (dropPercent >= rule.PercentDropThreshold.Value)
            {
                return new RuleEvaluationResult(
                    true,
                    $"Цена снизилась на {dropPercent.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)}%: {newPrice:N0} ₽ (было {previousPrice:N0} ₽)");
            }
        }

        return new RuleEvaluationResult(false);
    }
}
