namespace PricePulse.Core.Bot;

public class TelegramBotOptions
{
    public const string SectionName = "Telegram";
    public string? BotToken { get; set; }
    public bool Enabled { get; set; } = true;
}
