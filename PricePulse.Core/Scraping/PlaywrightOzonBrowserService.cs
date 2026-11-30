using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using PricePulse.Core.Exceptions;

namespace PricePulse.Core.Scraping;

/// <summary>Режим окна браузера при собственном запуске (не влияет на подключение через CDP).</summary>
public enum OzonBrowserMode
{
    /// <summary>Обычное видимое окно. Нужен для первого запуска и ручного прохождения проверки.</summary>
    Visible,

    /// <summary>
    /// Полноценный headed-Chrome, но окно вынесено за пределы экрана — на экране ничего не появляется,
    /// а отпечаток остаётся «как у обычного браузера». Рекомендуемый режим для Windows/macOS.
    /// </summary>
    OffScreen,

    /// <summary>
    /// Настоящий headless. Ничего не показывается и не требует дисплея (подходит для серверов),
    /// но Ozon чаще показывает challenge.
    /// </summary>
    Headless
}

/// <summary>
/// Загружает страницы Ozon через настоящий Chrome.
/// Порядок подключения:
///   1. CDP к уже запущенному Chrome (chrome --remote-debugging-port=9222) — реальные cookie и отпечаток;
///   2. постоянный профиль в видимом (headed) режиме через системный Chrome, затем bundled Chromium.
/// Отпечаток браузера (UA, заголовки, navigator.*) не подменяется: рассинхрон с реальным Chrome
/// определяется антиботом хуже, чем честный браузер.
/// </summary>
public class PlaywrightOzonBrowserService : IOzonBrowserService
{
    private const string DefaultCdpEndpoint = "http://localhost:9222";
    private const string CdpEndpointEnvVar = "OZON_CDP_ENDPOINT";
    private const string OzonHomeUrl = "https://www.ozon.ru/";
    private const int MaxAntibotRetries = 3;

    private const string OzonReadySelector = "[data-widget='webPrice']";
    private const string WildberriesReadySelector =
        "[data-testid='product-price-final'], [class*='priceBlockFinalPrice'], [class*='productTitle'], [class*='productImtName'], h1";

    private static readonly object DriverLock = new();
    private static bool _driverInstalled;

    private readonly ILogger<PlaywrightOzonBrowserService>? _logger;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private readonly SemaphoreSlim _requestLock = new(1, 1); // страницы грузим строго по одной
    private readonly string _cdpEndpoint;

    private IPlaywright? _playwright;
    private volatile IBrowserContext? _context;
    private bool _isDisposed;
    private bool _warmedUp;
    private bool _ownsContext;

    public PlaywrightOzonBrowserService(ILogger<PlaywrightOzonBrowserService>? logger = null)
    {
        _logger = logger;
        _cdpEndpoint = Environment.GetEnvironmentVariable(CdpEndpointEnvVar) ?? DefaultCdpEndpoint;

        var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        UserDataDir = Path.Combine(baseDir, "PricePulse", "ozon_browser_profile");
    }

    public string UserDataDir { get; }

    /// <summary>Сколько ждать, пока заглушка сама выставит cookie и перезагрузит страницу.</summary>
    public TimeSpan ChallengeAutoWait { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Дополнительное время на последней попытке, чтобы пользователь мог пройти проверку руками
    /// в открытом окне браузера. По умолчанию 0 (сервис работает без участия человека).
    /// </summary>
    public TimeSpan ManualSolveWait { get; init; } = TimeSpan.Zero;

    /// <summary>
    /// Режим окна при собственном запуске браузера. По умолчанию окно прячется за экран.
    /// Ручное прохождение проверки (ManualSolveWait) возможно только в режиме Visible.
    /// </summary>
    public OzonBrowserMode Mode { get; init; } = OzonBrowserMode.OffScreen;

    public static void EnsureChromiumInstalled()
    {
        if (_driverInstalled) return;

        lock (DriverLock)
        {
            if (_driverInstalled) return;

            try
            {
                // Нужен только для fallback на bundled Chromium; ошибку установки не считаем фатальной.
                Microsoft.Playwright.Program.Main(["install", "chromium"]);
            }
            catch
            {
                // best-effort
            }

            _driverInstalled = true;
        }
    }

    public async Task<string> GetPageHtmlAsync(string url, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        await _requestLock.WaitAsync(cancellationToken);
        try
        {
            var context = await GetContextAsync(cancellationToken);

            // Прогрев: получаем базовые cookie на главной до обращения к карточке товара.
            if (!_warmedUp)
            {
                _warmedUp = true;
                await WarmupSessionAsync(context, cancellationToken);
            }

            // Небольшая случайная пауза между запросами, чтобы не выглядеть как поток.
            await Task.Delay(Random.Shared.Next(500, 1500), cancellationToken);

            for (var attempt = 0; attempt <= MaxAntibotRetries; attempt++)
            {
                var isLastAttempt = attempt == MaxAntibotRetries;
                var wait = isLastAttempt ? ChallengeAutoWait + ManualSolveWait : ChallengeAutoWait;

                var html = await LoadPageAsync(context, url, wait, cancellationToken);
                if (!OzonScraper.IsAntibotChallenge(html))
                {
                    return html;
                }

                if (isLastAttempt)
                {
                    break;
                }

                var delay = TimeSpan.FromSeconds(3 + attempt * 4);
                _logger?.LogWarning(
                    "Antibot challenge on attempt {Attempt}/{Max} for {Url}; warming up and retrying in {Delay}s.",
                    attempt + 1, MaxAntibotRetries + 1, url, delay.TotalSeconds);

                await Task.Delay(delay, cancellationToken);
                await WarmupSessionAsync(context, cancellationToken);
            }

            throw new MarketplaceUnavailableException(
                "Ozon временно заблокировал доступ к товару (Antibot Challenge).");
        }
        finally
        {
            _requestLock.Release();
        }
    }

    // ───────────────────────── context ─────────────────────────

    private async Task<IBrowserContext> GetContextAsync(CancellationToken cancellationToken)
    {
        if (_context is { } existing)
        {
            return existing;
        }

        await _initLock.WaitAsync(cancellationToken);
        try
        {
            if (_context is { } created)
            {
                return created;
            }

            EnsureChromiumInstalled();
            _playwright ??= await Playwright.CreateAsync();

            var context = await TryConnectOverCdpAsync() ?? await LaunchPersistentContextAsync();

            // Если пользователь закрыл окно браузера — при следующем запросе поднимем контекст заново.
            context.Close += OnContextClosed;

            _context = context;
            _warmedUp = false;
            return context;
        }
        finally
        {
            _initLock.Release();
        }
    }

    private void OnContextClosed(object? sender, IBrowserContext closed)
    {
        if (ReferenceEquals(_context, closed))
        {
            _logger?.LogWarning("Browser context was closed; it will be recreated on the next request.");
            _context = null;
            _warmedUp = false;
        }
    }

    /// <summary>
    /// Подключение к запущенному Chrome. Берём контекст по умолчанию (index 0): в нём реальные cookie
    /// и сессия Ozon. Новый контекст через CDP был бы пустым и снова получил бы challenge.
    /// </summary>
    private async Task<IBrowserContext?> TryConnectOverCdpAsync()
    {
        try
        {
            var browser = await _playwright!.Chromium.ConnectOverCDPAsync(
                _cdpEndpoint,
                new BrowserTypeConnectOverCDPOptions { Timeout = 5000 });

            if (browser.Contexts.Count == 0)
            {
                throw new InvalidOperationException("Chrome has no contexts via CDP.");
            }

            _ownsContext = false;
            _logger?.LogInformation("Connected to existing Chrome via CDP at {Endpoint}.", _cdpEndpoint);
            return browser.Contexts[0];
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex,
                "Could not connect to Chrome via CDP at {Endpoint}. Start Chrome with --remote-debugging-port=9222 " +
                "to reuse a real session. Falling back to a persistent profile.",
                _cdpEndpoint);
            return null;
        }
    }

    private async Task<IBrowserContext> LaunchPersistentContextAsync()
    {
        var args = new List<string> { "--disable-blink-features=AutomationControlled" };
        if (Mode == OzonBrowserMode.OffScreen)
        {
            // Окно существует, но находится за пределами экрана. Не используем --start-minimized:
            // свёрнутое окно троттлит рендер и таймеры.
            args.Add("--window-position=-32000,-32000");
            args.Add("--window-size=1366,768");
        }

        var options = new BrowserTypeLaunchPersistentContextOptions
        {
            // headless заметно повышает вероятность challenge, поэтому по умолчанию — headed за экраном
            Headless = Mode == OzonBrowserMode.Headless,
            Locale = "ru-RU",
            TimezoneId = "Europe/Moscow",
            ViewportSize = new ViewportSize { Width = 1366, Height = 768 },
            Args = args,
            IgnoreDefaultArgs = ["--enable-automation"],
            // UserAgent, ExtraHTTPHeaders и init-скрипты намеренно не задаём:
            // настоящий Chrome сам отдаёт согласованный отпечаток.
        };

        IBrowserContext context;
        try
        {
            options.Channel = "chrome";
            context = await _playwright!.Chromium.LaunchPersistentContextAsync(UserDataDir, options);
            _logger?.LogInformation("Persistent context started with system Chrome at {Dir}.", UserDataDir);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "System Chrome unavailable, falling back to bundled Chromium.");
            options.Channel = null;
            context = await _playwright!.Chromium.LaunchPersistentContextAsync(UserDataDir, options);
            _logger?.LogInformation("Persistent context started with bundled Chromium at {Dir}.", UserDataDir);
        }

        _ownsContext = true;
        return context;
    }

    // ───────────────────────── pages ─────────────────────────

    private async Task<string> LoadPageAsync(
        IBrowserContext context, string url, TimeSpan challengeWait, CancellationToken cancellationToken)
    {
        var page = await context.NewPageAsync();
        try
        {
            await page.GotoAsync(url, new PageGotoOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded,
                Timeout = 30000
            });

            // Заглушка сама выставляет cookie и перезагружает страницу — ждём этого на той же вкладке.
            var html = await WaitForChallengeToPassAsync(page, challengeWait, cancellationToken);
            if (OzonScraper.IsAntibotChallenge(html))
            {
                return html;
            }

            await TryWaitForNetworkIdleAsync(page, 10000);
            await TryWaitForSelectorAsync(page, ReadySelectorFor(url), 5000);

            return await page.ContentAsync();
        }
        finally
        {
            await SafeCloseAsync(page);
        }
    }

    private static async Task<string> WaitForChallengeToPassAsync(
        IPage page, TimeSpan wait, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + wait;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var html = await TryReadContentAsync(page);
            if (html is not null && !OzonScraper.IsAntibotChallenge(html))
            {
                return html;
            }

            if (DateTime.UtcNow >= deadline)
            {
                return html ?? await page.ContentAsync();
            }

            await Task.Delay(500, cancellationToken);
        }
    }

    /// <summary>null — страница в процессе навигации (обычно это перезагрузка после проверки).</summary>
    private static async Task<string?> TryReadContentAsync(IPage page)
    {
        try
        {
            return await page.ContentAsync();
        }
        catch (PlaywrightException)
        {
            return null;
        }
    }

    private async Task WarmupSessionAsync(IBrowserContext context, CancellationToken cancellationToken)
    {
        IPage? page = null;
        try
        {
            page = await context.NewPageAsync();

            await page.GotoAsync(OzonHomeUrl, new PageGotoOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded,
                Timeout = 30000
            });

            await WaitForChallengeToPassAsync(page, ChallengeAutoWait, cancellationToken);
            await TryWaitForNetworkIdleAsync(page, 15000);

            // Имитация обычного поведения: прокрутка и движение мыши.
            await page.Mouse.MoveAsync(Random.Shared.Next(300, 700), Random.Shared.Next(250, 500), new MouseMoveOptions { Steps = 15 });
            await page.EvaluateAsync("window.scrollTo(0, document.body.scrollHeight / 3)");
            await Task.Delay(Random.Shared.Next(1500, 2800), cancellationToken);
            await page.Mouse.MoveAsync(Random.Shared.Next(600, 900), Random.Shared.Next(400, 650), new MouseMoveOptions { Steps = 15 });
            await Task.Delay(Random.Shared.Next(800, 1600), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Прогрев — best-effort.
            _logger?.LogDebug(ex, "Session warmup failed.");
        }
        finally
        {
            if (page is not null)
            {
                await SafeCloseAsync(page);
            }
        }
    }

    private static string ReadySelectorFor(string url) =>
        url.Contains("wildberries.ru", StringComparison.OrdinalIgnoreCase)
            ? WildberriesReadySelector
            : OzonReadySelector;

    private static async Task TryWaitForNetworkIdleAsync(IPage page, float timeoutMs)
    {
        try
        {
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle, new PageWaitForLoadStateOptions { Timeout = timeoutMs });
        }
        catch (TimeoutException)
        {
            // Часть страниц никогда не достигает networkidle — берём что есть.
        }
    }

    private static async Task TryWaitForSelectorAsync(IPage page, string selector, float timeoutMs)
    {
        try
        {
            await page.WaitForSelectorAsync(selector, new PageWaitForSelectorOptions { Timeout = timeoutMs });
        }
        catch (Exception)
        {
            // Селектора может не быть (нет в наличии, страница ошибки).
        }
    }

    private static async Task SafeCloseAsync(IPage page)
    {
        try
        {
            await page.CloseAsync();
        }
        catch
        {
            // Контекст мог быть уже закрыт.
        }
    }

    // ───────────────────────── dispose ─────────────────────────

    public async ValueTask DisposeAsync()
    {
        if (_isDisposed) return;
        _isDisposed = true;

        var context = _context;
        _context = null;

        if (context is not null)
        {
            context.Close -= OnContextClosed;

            // Чужой Chrome (CDP) не закрываем — только отключаемся через Dispose Playwright.
            if (_ownsContext)
            {
                try
                {
                    await context.CloseAsync();
                }
                catch
                {
                    // уже закрыт
                }
            }
        }

        _playwright?.Dispose();
        _playwright = null;
        _initLock.Dispose();
        _requestLock.Dispose();

        GC.SuppressFinalize(this);
    }
}
