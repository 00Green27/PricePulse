using System.Threading.Channels;

namespace PricePulse.Core.Monitoring;

public class PriceAlertChannel : IPriceAlertChannel
{
    private readonly Channel<PriceAlertEvent> _channel = Channel.CreateUnbounded<PriceAlertEvent>(
        new UnboundedChannelOptions { SingleWriter = false, SingleReader = false });

    public ChannelReader<PriceAlertEvent> Reader => _channel.Reader;
    public ChannelWriter<PriceAlertEvent> Writer => _channel.Writer;

    public ValueTask PublishAsync(PriceAlertEvent alertEvent, CancellationToken cancellationToken = default)
    {
        return _channel.Writer.WriteAsync(alertEvent, cancellationToken);
    }
}
