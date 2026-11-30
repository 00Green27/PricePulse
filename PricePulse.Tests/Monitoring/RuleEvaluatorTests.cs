using FluentAssertions;
using PricePulse.Core.Domain.Entities;
using PricePulse.Core.Monitoring;

namespace PricePulse.Tests.Monitoring;

public class RuleEvaluatorTests
{
    private readonly RuleEvaluator _evaluator = new();

    [Fact]
    public void Evaluate_TargetPriceReached_TriggersAlert()
    {
        var rule = new NotificationRule
        {
            TargetPrice = 5000m,
            IsActive = true
        };

        var result = _evaluator.Evaluate(rule, previousPrice: 5500m, newPrice: 4900m, previousInStock: true, newInStock: true);

        result.ShouldTrigger.Should().BeTrue();
        result.Reason.Should().Contain("Целевая цена достигнута");
    }

    [Fact]
    public void Evaluate_TargetPriceAlreadyReachedEarlier_DoesNotTriggerAgain()
    {
        var rule = new NotificationRule
        {
            TargetPrice = 5000m,
            IsActive = true
        };

        // Price was already 4900m and dropped to 4800m
        var result = _evaluator.Evaluate(rule, previousPrice: 4900m, newPrice: 4800m, previousInStock: true, newInStock: true);

        result.ShouldTrigger.Should().BeFalse();
    }

    [Fact]
    public void Evaluate_PercentDropThresholdMet_TriggersAlert()
    {
        var rule = new NotificationRule
        {
            PercentDropThreshold = 10m,
            IsActive = true
        };

        // 1000 -> 850 (15% drop >= 10%)
        var result = _evaluator.Evaluate(rule, previousPrice: 1000m, newPrice: 850m, previousInStock: true, newInStock: true);

        result.ShouldTrigger.Should().BeTrue();
        result.Reason.Should().Contain("15.0%");
    }

    [Fact]
    public void Evaluate_PercentDropThresholdNotMet_DoesNotTrigger()
    {
        var rule = new NotificationRule
        {
            PercentDropThreshold = 20m,
            IsActive = true
        };

        // 1000 -> 950 (5% drop < 20%)
        var result = _evaluator.Evaluate(rule, previousPrice: 1000m, newPrice: 950m, previousInStock: true, newInStock: true);

        result.ShouldTrigger.Should().BeFalse();
    }

    [Fact]
    public void Evaluate_ItemBackInStock_TriggersAlert()
    {
        var rule = new NotificationRule
        {
            NotifyOnInStock = true,
            IsActive = true
        };

        var result = _evaluator.Evaluate(rule, previousPrice: 1000m, newPrice: 1000m, previousInStock: false, newInStock: true);

        result.ShouldTrigger.Should().BeTrue();
        result.Reason.Should().Contain("в наличии");
    }

    [Fact]
    public void Evaluate_PriceIncreased_DoesNotTrigger()
    {
        var rule = new NotificationRule
        {
            TargetPrice = 5000m,
            PercentDropThreshold = 10m,
            IsActive = true
        };

        var result = _evaluator.Evaluate(rule, previousPrice: 6000m, newPrice: 7000m, previousInStock: true, newInStock: true);

        result.ShouldTrigger.Should().BeFalse();
    }

    [Fact]
    public void Evaluate_InactiveRule_DoesNotTrigger()
    {
        var rule = new NotificationRule
        {
            TargetPrice = 5000m,
            IsActive = false
        };

        var result = _evaluator.Evaluate(rule, previousPrice: 6000m, newPrice: 4000m, previousInStock: true, newInStock: true);

        result.ShouldTrigger.Should().BeFalse();
    }
}
