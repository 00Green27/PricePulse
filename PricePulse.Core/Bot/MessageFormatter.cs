using System.Text;
using PricePulse.Core.Monitoring;
using PricePulse.Core.Scraping;

namespace PricePulse.Core.Bot;

public static class MessageFormatter
{
    public static string FormatAlert(PriceAlertEvent alert)
    {
        var sb = new StringBuilder();
        sb.AppendLine("🔔 **PricePulse Уведомление**");
        sb.AppendLine();
        sb.AppendLine($"📦 **[{EscapeMarkdown(alert.ProductTitle)}]({alert.ProductUrl})**");
        sb.AppendLine();

        if (alert.PreviousPrice > alert.NewPrice && alert.PreviousPrice > 0)
        {
            var discount = (alert.PreviousPrice - alert.NewPrice) / alert.PreviousPrice * 100m;
            sb.AppendLine($"💰 **Новая цена:** {FormatPrice(alert.NewPrice)} ₽ (-{discount:F0}%)");
            sb.AppendLine($"🏷 **Предыдущая цена:** {FormatPrice(alert.PreviousPrice)} ₽");
        }
        else
        {
            sb.AppendLine($"💰 **Текущая цена:** {FormatPrice(alert.NewPrice)} ₽");
        }

        if (alert.OriginalPrice.HasValue && alert.OriginalPrice.Value > alert.NewPrice)
        {
            sb.AppendLine($"📊 **Базовая цена:** {FormatPrice(alert.OriginalPrice.Value)} ₽");
        }

        sb.AppendLine($"ℹ️ **Статус:** {(alert.InStock ? "В наличии" : "Нет в наличии")}");
        sb.AppendLine($"🎯 **Причина:** {alert.TriggerReason}");
        sb.AppendLine();
        sb.AppendLine($"🔗 [Перейти к товару]({alert.ProductUrl})");

        return sb.ToString();
    }

    public static string FormatProductCheck(ScrapedProductInfo product, string url)
    {
        var sb = new StringBuilder();
        sb.AppendLine("🔍 **Информация о товаре**");
        sb.AppendLine();
        sb.AppendLine($"📦 **[{EscapeMarkdown(product.Title)}]({url})**");
        sb.AppendLine();

        if (product.CurrentPrice > 0)
        {
            sb.AppendLine($"💰 **Цена:** {FormatPrice(product.CurrentPrice)} ₽");
        }

        if (product.OriginalPrice.HasValue && product.OriginalPrice.Value > product.CurrentPrice)
        {
            sb.AppendLine($"📊 **Базовая цена:** {FormatPrice(product.OriginalPrice.Value)} ₽");
        }

        sb.AppendLine($"ℹ️ **Наличие:** {(product.InStock ? "В наличии" : "Нет в наличии")}");
        sb.AppendLine($"🏷 **Артикул:** `{product.Sku}`");
        sb.AppendLine();
        sb.AppendLine($"🔗 [Открыть в магазине]({url})");

        return sb.ToString();
    }

    private static string FormatPrice(decimal price)
    {
        return price.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("ru-RU"))
            .Replace('\u00a0', ' ')
            .Replace('\u202f', ' ');
    }

    public static string FormatStartMessage(string? userName)
    {
        var name = string.IsNullOrWhiteSpace(userName) ? "друг" : userName;
        return $"""
        👋 Здравствуйте, {name}!

        Я бот сервиса **PricePulse** для отслеживания цен и скидок.

        **Что я умею:**
        • 🔍 Мгновенно проверить цену по ссылке на товар.
        • 📈 Отслеживать динамику стоимости и появление в наличии.
        • ⚡ Присылать мгновенное уведомление, когда цена упадет.

        **Поддерживаемые маркетплейсы:**
        • Wildberries (включая короткие ссылки)
        • Ozon (включая короткие ссылки `ozon.ru/t/...`)
        • Яндекс.Маркет (включая короткие ссылки `market.yandex.ru/cc/...`, `ya.cc/...`)

        **Как начать:**
        Просто отправьте мне ссылку на любой товар, и я покажу его текущую цену!
        """;
    }

    private static string EscapeMarkdown(string text)
    {
        return text.Replace("[", "(").Replace("]", ")");
    }
}
