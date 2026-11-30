using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PricePulse.Core.Data;
using PricePulse.Core.Monitoring;
using PricePulse.Core.Scraping;

namespace PricePulse.Core;

public static class DependencyInjection
{
    public static IServiceCollection AddPricePulseCore(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? "Data Source=pricepulse.db";

        services.AddDbContext<PricePulseDbContext>(options =>
        {
            if (connectionString.Contains("Host=", StringComparison.OrdinalIgnoreCase) ||
                connectionString.Contains("Server=", StringComparison.OrdinalIgnoreCase))
            {
                options.UseNpgsql(connectionString);
            }
            else
            {
                options.UseSqlite(connectionString);
            }
        });

        services.AddHttpClient<IUrlResolver, UrlResolver>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        });

        services.AddHttpClient<WildberriesScraper>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        })
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            EnableMultipleHttp2Connections = true,
            SslOptions = new System.Net.Security.SslClientAuthenticationOptions
            {
                EnabledSslProtocols = System.Security.Authentication.SslProtocols.Tls12 | System.Security.Authentication.SslProtocols.Tls13
            }
        });

        services.AddSingleton<PlaywrightOzonBrowserService>();
        services.AddSingleton<IOzonBrowserService>(sp => sp.GetRequiredService<PlaywrightOzonBrowserService>());
        services.AddSingleton<IBrowserService>(sp => sp.GetRequiredService<PlaywrightOzonBrowserService>());
        services.AddTransient<OzonScraper>();

        services.AddHttpClient<YandexMarketScraper>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        });

        services.AddTransient<IMarketplaceScraper>(sp => sp.GetRequiredService<WildberriesScraper>());
        services.AddTransient<IMarketplaceScraper>(sp => sp.GetRequiredService<OzonScraper>());
        services.AddTransient<IMarketplaceScraper>(sp => sp.GetRequiredService<YandexMarketScraper>());

        services.AddSingleton<IScraperFactory, ScraperFactory>();

        services.Configure<PriceMonitorOptions>(configuration.GetSection(PriceMonitorOptions.SectionName));
        services.Configure<PricePulse.Core.Bot.TelegramBotOptions>(configuration.GetSection(PricePulse.Core.Bot.TelegramBotOptions.SectionName));
        services.AddSingleton<IPriceAlertChannel, PriceAlertChannel>();
        services.AddSingleton<IRuleEvaluator, RuleEvaluator>();
        services.AddScoped<IPriceMonitorService, PriceMonitorService>();

        return services;
    }
}
