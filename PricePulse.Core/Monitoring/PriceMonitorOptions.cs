namespace PricePulse.Core.Monitoring;

public class PriceMonitorOptions
{
    public const string SectionName = "PriceMonitor";
    public int CheckIntervalMinutes { get; set; } = 60;
    public int WorkerPollIntervalSeconds { get; set; } = 30;
}
