using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PricePulse.Core.Bot;
using PricePulse.Core.Data;
using PricePulse.Core.Domain.Entities;
using PricePulse.Core.Scraping;
using Telegram.Bot;
using Telegram.Bot.Polling;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace PricePulse.Web.Services;

public class TelegramBotWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptions<TelegramBotOptions> _options;
    private readonly ILogger<TelegramBotWorker> _logger;

    public TelegramBotWorker(
        IServiceScopeFactory scopeFactory,
        IOptions<TelegramBotOptions> options,
        ILogger<TelegramBotWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var token = _options.Value.BotToken;
        if (!_options.Value.Enabled || string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Telegram bot token is not configured or bot is disabled. TelegramBotWorker is running in degraded mode.");
            return;
        }

        try
        {
            var botClient = new TelegramBotClient(token);
            var me = await botClient.GetMe(stoppingToken);
            _logger.LogInformation("TelegramBotWorker connected as @{Username} ({Id})", me.Username, me.Id);

            var receiverOptions = new ReceiverOptions
            {
                AllowedUpdates = [UpdateType.Message, UpdateType.CallbackQuery]
            };

            await botClient.ReceiveAsync(
                HandleUpdateAsync,
                HandleErrorAsync,
                receiverOptions,
                stoppingToken
            );
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "TelegramBotWorker encountered an error on start");
        }
    }

    private async Task HandleUpdateAsync(ITelegramBotClient botClient, Update update, CancellationToken cancellationToken)
    {
        try
        {
            if (update.Type == UpdateType.Message && update.Message is not null)
            {
                await HandleMessageAsync(botClient, update.Message, cancellationToken);
            }
            else if (update.Type == UpdateType.CallbackQuery && update.CallbackQuery is not null)
            {
                await HandleCallbackQueryAsync(botClient, update.CallbackQuery, cancellationToken);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error handling Telegram update {UpdateId}", update.Id);
        }
    }

    private async Task HandleMessageAsync(ITelegramBotClient botClient, Message message, CancellationToken cancellationToken)
    {
        var text = message.Text?.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PricePulseDbContext>();

        var user = await EnsureUserAsync(db, message.Chat.Id, cancellationToken);

        if (text.StartsWith("/start", StringComparison.OrdinalIgnoreCase))
        {
            var welcome = MessageFormatter.FormatStartMessage(message.From?.FirstName);
            await botClient.SendMessage(
                chatId: message.Chat.Id,
                text: welcome,
                parseMode: ParseMode.Markdown,
                cancellationToken: cancellationToken
            );
            return;
        }

        if (text.Contains("http://", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("https://", StringComparison.OrdinalIgnoreCase))
        {
            var resolver = scope.ServiceProvider.GetRequiredService<IUrlResolver>();
            var scraperFactory = scope.ServiceProvider.GetRequiredService<IScraperFactory>();

            try
            {
                var resolved = await resolver.ResolveAsync(text, cancellationToken);
                var scraper = scraperFactory.GetScraper(resolved.Marketplace);
                var scraped = await scraper.ScrapeAsync(resolved.CanonicalUrl, cancellationToken);

                var responseText = MessageFormatter.FormatProductCheck(scraped, resolved.CanonicalUrl);
                var inlineKeyboard = new InlineKeyboardMarkup(new[]
                {
                    InlineKeyboardButton.WithCallbackData("🔔 Следить за ценой", $"track:{resolved.Marketplace}:{resolved.Sku}"),
                    InlineKeyboardButton.WithUrl("🛒 В магазин", resolved.CanonicalUrl)
                });

                await botClient.SendMessage(
                    chatId: message.Chat.Id,
                    text: responseText,
                    parseMode: ParseMode.Markdown,
                    replyMarkup: inlineKeyboard,
                    cancellationToken: cancellationToken
                );
            }
            catch (PricePulse.Core.Exceptions.MarketplaceUnavailableException ex)
            {
                _logger.LogWarning(ex, "Marketplace unavailable for text {Text}", text);
                await botClient.SendMessage(
                    chatId: message.Chat.Id,
                    text: "⚠️ Маркетплейс временно заблокировал доступ или запросил проверку защиты. Пожалуйста, повторите попытку через пару минут.",
                    cancellationToken: cancellationToken
                );
            }
            catch (PricePulse.Core.Exceptions.ProductNotFoundException ex)
            {
                _logger.LogWarning(ex, "Product not found for text {Text}", text);
                await botClient.SendMessage(
                    chatId: message.Chat.Id,
                    text: "❌ Товар не найден. Пожалуйста, проверьте ссылку или артикул.",
                    cancellationToken: cancellationToken
                );
            }
            catch (NotSupportedException)
            {
                await botClient.SendMessage(
                    chatId: message.Chat.Id,
                    text: "ℹ️ Этот маркетплейс пока не поддерживается. Поддерживаются ссылки на Wildberries, Ozon и Яндекс.Маркет.",
                    cancellationToken: cancellationToken
                );
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to scrape product from message text: {Text}", text);
                await botClient.SendMessage(
                    chatId: message.Chat.Id,
                    text: "Не удалось получить информацию по этой ссылке. Пожалуйста, убедитесь, что ссылка ведет на Wildberries, Ozon или Яндекс.Маркет.",
                    cancellationToken: cancellationToken
                );
            }
            return;
        }

        await botClient.SendMessage(
            chatId: message.Chat.Id,
            text: "Отправьте мне ссылку на товар с Wildberries, Ozon или Яндекс.Маркета, чтобы узнать актуальную цену!",
            cancellationToken: cancellationToken
        );
    }

    private async Task HandleCallbackQueryAsync(ITelegramBotClient botClient, CallbackQuery query, CancellationToken cancellationToken)
    {
        if (query.Data is null || !query.Data.StartsWith("track:") || query.Message is null)
        {
            return;
        }

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PricePulseDbContext>();

        var user = await EnsureUserAsync(db, query.Message.Chat.Id, cancellationToken);

        var parts = query.Data.Split(':');
        if (parts.Length >= 3 && Enum.TryParse<PricePulse.Core.Domain.Enums.MarketplaceType>(parts[1], out var marketplace))
        {
            var sku = parts[2];
            var existingItem = await db.TrackedItems
                .FirstOrDefaultAsync(t => t.UserId == user.Id && t.Marketplace == marketplace && t.Sku == sku, cancellationToken);

            if (existingItem is null)
            {
                var newItem = new TrackedItem
                {
                    UserId = user.Id,
                    Marketplace = marketplace,
                    Sku = sku,
                    Url = query.Message.Text ?? string.Empty,
                    CanonicalUrl = query.Message.Text ?? string.Empty,
                    Title = $"Товар #{sku}",
                    IsActive = true
                };

                newItem.NotificationRules.Add(new NotificationRule
                {
                    PercentDropThreshold = 5m,
                    NotifyOnInStock = true,
                    IsActive = true
                });

                db.TrackedItems.Add(newItem);
                await db.SaveChangesAsync(cancellationToken);
            }

            await botClient.AnswerCallbackQuery(
                callbackQueryId: query.Id,
                text: "✅ Товар добавлен в список отслеживания!",
                showAlert: true,
                cancellationToken: cancellationToken
            );
        }
    }

    private static async Task<PricePulse.Core.Domain.Entities.User> EnsureUserAsync(PricePulseDbContext db, long telegramChatId, CancellationToken cancellationToken)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.TelegramChatId == telegramChatId, cancellationToken);
        if (user is null)
        {
            user = new PricePulse.Core.Domain.Entities.User
            {
                TelegramChatId = telegramChatId,
                Email = $"tg_{telegramChatId}@telegram.pricepulse.dev"
            };
            db.Users.Add(user);
            await db.SaveChangesAsync(cancellationToken);
        }
        return user;
    }

    private Task HandleErrorAsync(ITelegramBotClient botClient, Exception exception, CancellationToken cancellationToken)
    {
        _logger.LogError(exception, "TelegramBot error");
        return Task.CompletedTask;
    }
}
