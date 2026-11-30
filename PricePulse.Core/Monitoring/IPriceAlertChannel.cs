using System.Threading.Channels;

namespace PricePulse.Core.Monitoring;

public interface IPriceAlertChannel
{
    ChannelReader<PriceAlertEvent> Reader { get; }
    ChannelWriter<PriceAlertEvent> Writer { get; }
    ValueTask PublishAsync(PriceAlertEvent alertEvent, CancellationToken cancellationToken = default);
}
