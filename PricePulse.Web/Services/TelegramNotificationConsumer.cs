using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PricePulse.Core.Bot;
using PricePulse.Core.Data;
using PricePulse.Core.Domain.Entities;
using PricePulse.Core.Monitoring;
using Telegram.Bot;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace PricePulse.Web.Services;

public class TelegramNotificationConsumer : BackgroundService
{
    private readonly IPriceAlertChannel _alertChannel;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptions<TelegramBotOptions> _options;
    private readonly ILogger<TelegramNotificationConsumer> _logger;

    public TelegramNotificationConsumer(
        IPriceAlertChannel alertChannel,
        IServiceScopeFactory scopeFactory,
        IOptions<TelegramBotOptions> options,
        ILogger<TelegramNotificationConsumer> logger)
    {
        _alertChannel = alertChannel;
        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("TelegramNotificationConsumer started listening to price alert channel");

        TelegramBotClient? botClient = null;
        if (_options.Value.Enabled && !string.IsNullOrWhiteSpace(_options.Value.BotToken))
        {
            botClient = new TelegramBotClient(_options.Value.BotToken);
        }

        await foreach (var alert in _alertChannel.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                if (botClient is null)
                {
                    _logger.LogInformation("Alert received for product '{Title}' (Price: {Price} ₽), but Telegram bot is disabled",
                        alert.ProductTitle, alert.NewPrice);
                    continue;
                }

                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<PricePulseDbContext>();

                var user = await db.Users.FirstOrDefaultAsync(u => u.Id == alert.UserId, stoppingToken);
                if (user?.TelegramChatId is null)
                {
                    _logger.LogDebug("User {UserId} has no TelegramChatId linked, skipping Telegram notification", alert.UserId);
                    continue;
                }

                var text = MessageFormatter.FormatAlert(alert);
                var inlineKeyboard = new InlineKeyboardMarkup(new[]
                {
                    InlineKeyboardButton.WithUrl("🛒 Купить на маркетплейсе", alert.ProductUrl)
                });

                var isSuccessful = true;
                try
                {
                    await botClient.SendMessage(
                        chatId: user.TelegramChatId.Value,
                        text: text,
                        parseMode: ParseMode.Markdown,
                        replyMarkup: inlineKeyboard,
                        cancellationToken: stoppingToken
                    );
                }
                catch (Exception ex)
                {
                    isSuccessful = false;
                    _logger.LogError(ex, "Failed to send Telegram alert to chat {ChatId}", user.TelegramChatId);
                }

                var history = new AlertHistory
                {
                    TrackedItemId = alert.TrackedItemId,
                    UserId = alert.UserId,
                    TriggeredPrice = alert.NewPrice,
                    Message = alert.TriggerReason,
                    Channel = "Telegram",
                    IsSuccessful = isSuccessful,
                    SentAt = DateTimeOffset.UtcNow
                };

                db.AlertHistories.Add(history);
                await db.SaveChangesAsync(stoppingToken);

                // Anti-flood: rate limit to avoid hitting Telegram 30 msg/sec limit
                await Task.Delay(50, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing price alert event");
            }
        }

        _logger.LogInformation("TelegramNotificationConsumer stopped");
    }
}
