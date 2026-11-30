using PricePulse.Core.Domain.Entities;

namespace PricePulse.Core.Monitoring;

public interface IRuleEvaluator
{
    RuleEvaluationResult Evaluate(NotificationRule rule, decimal previousPrice, decimal newPrice, bool previousInStock, bool newInStock);
}
