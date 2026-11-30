---
task_list_id: plan-2026-11-21-marketplace-scraping-fix
---

# Implementation Plan: Marketplace Scraping & Parser Stabilization

## Overview
Устранение блокировок и ошибок при добавлении товаров с трех ключевых маркетплейсов:
1. Wildberries: исправление определения наличия (`inStock`), обход WBaas блокировок (`403 Forbidden`) через мобильные заголовки и учет `totalQuantity`.
2. Яндекс.Маркет: исправление разбора цен и ссылок (поддержка узких неразрывных пробелов `\u202f`, расширение regex под `/card?sku=`, `/models/` и чтение `__PRELOADED_STATE__`).
3. Ozon: обход страницы защиты от ботов (Antibot Challenge) с помощью встроенного в сервис headless-браузера Playwright с автоматической инициализацией Chromium и stealth-параметрами.
4. Диагностика: информативные сообщения об ошибках в веб-интерфейсе и Telegram-боте при сбоях сбора данных.

## Context
- Функциональный план MVP: [docs/plans/2026-11-11-pricepulse-mvp.md](file:///D:/Dev/vibe/PricePulse/docs/plans/2026-11-11-pricepulse-mvp.md)
- Текущие парсеры:
  - Wildberries: [PricePulse.Core/Scraping/WildberriesScraper.cs](file:///D:/Dev/vibe/PricePulse/PricePulse.Core/Scraping/WildberriesScraper.cs)
  - Яндекс.Маркет: [PricePulse.Core/Scraping/YandexMarketScraper.cs](file:///D:/Dev/vibe/PricePulse/PricePulse.Core/Scraping/YandexMarketScraper.cs)
  - Ozon: [PricePulse.Core/Scraping/OzonScraper.cs](file:///D:/Dev/vibe/PricePulse/PricePulse.Core/Scraping/OzonScraper.cs)
  - Резолвер ссылок: [PricePulse.Core/Scraping/UrlResolver.cs](file:///D:/Dev/vibe/PricePulse/PricePulse.Core/Scraping/UrlResolver.cs)
- Проблема:
  - Ozon возвращает `Antibot Challenge Page` на прямые HTTP-запросы `HttpClient`.
  - Wildberries возвращает `403 Forbidden` (`Server: wbaas`) на запрос `card.wb.ru/cards/v2/detail`, из-за чего в `WildberriesScraper` статус наличия всегда остается `inStock = false`, а цена — 0.
  - Яндекс.Маркет падает с ошибкой разбора строки из-за узких неразрывных пробелов (`\u202f`) в ценах и несовпадения регулярных выражений для ссылок современного вида (`/card?sku=...`).

## Design Decision
1. **Гибридная модель сбора данных:**
   - Для **Wildberries** и **Яндекс.Маркета** сохраняется легковесный сбор через `HttpClient` с обновленными мобильными заголовками, устойчивой очисткой unicode-символов и расширенными regex.
   - Для **Ozon** подключается `Microsoft.Playwright` (Chromium headless) как Singleton-служба `IOzonBrowserService`, запускаемая внутри процесса `PricePulse.Web`.
2. **Автоматический провижининг Playwright:**
   - Проверка наличия бинарных файлов Chromium при старте приложения с автоматическим вызовом `Microsoft.Playwright.Program.Main(["install", "chromium"])`, исключая необходимость ручной настройки хост-машины.
33: 3. **Понятная диагностика ошибок:**
   - Прекращение практики тихого подавления HTTP-ошибок (когда 403 маскировался под «нет в наличии»). Выброс специфических исключений (`MarketplaceUnavailableException`, `ProductNotFoundException`) с понятной локализацией в UI (`AddProductModal.razor`) и Telegram-боте.

---

## Implementation Phases

### Phase 1: Wildberries Scraping Stabilization
**Objective**: Восстановить корректное определение наличия и актуальных цен Wildberries, защитить запросы от блокировок WBaas, добавить явное логирование и обработку сетевых ошибок.

**Verification Approach**:
Юнит-тесты со снапшотами реальных ответов API Wildberries (с полями `totalQuantity`, `wh`, `sizes.stocks`), проверка работы мобильных заголовков, интеграционный тест на реальном артикуле WB.

**Tasks** (tests first, then implementation):
- [x] Write tests: `PricePulse.Tests/Scraping/WildberriesScraperTests.cs` (тесты на обработку `totalQuantity > 0`, обработку HTTP 403/429 со специфичным исключением, парсинг остатков при пустом массиве `stocks`).
- [x] Implement: Обновление `PricePulse.Core/Scraping/WildberriesScraper.cs`:
  - Добавить заголовки мобильного клиента WB (`User-Agent`, `x-requested-with`, `Accept-Language`, `Origin`).
  - Учесть `dest` и актуальные параметры запроса к `card.wb.ru/cards/v1/detail` / `v2/detail`.
  - Реализовать определение `inStock` по формуле: `(product.totalQuantity > 0) || (sizes.stocks.Any(s => s.qty > 0)) || (salePriceU > 0)`.
  - Заменить тихое проглатывание `IsSuccessStatusCode == false` на выброс информативного исключения с кодом ответа и телом ошибки.
- [x] Verify: `dotnet test --filter FullyQualifiedName~WildberriesScraperTests` завершается успешно.

**Exit Conditions**:
- Build Verification:
  - [x] `dotnet build PricePulse.slnx` без ошибок и предупреждений.
- Runtime Verification:
  - [x] Запрос к `WildberriesScraper` возвращает валидную цену и `InStock == true` для товара в наличии.
- Functional Verification:
  - [x] Все юнит-тесты `WildberriesScraperTests` зеленые.

---

### Phase 2: Yandex Market Parsing & SKU Resolution Fix
**Objective**: Устранить ошибку парсинга строк в Яндекс.Маркете, поддержать узкие неразрывные пробелы и новые форматы URL.

**Verification Approach**:
Тесты нормализации ссылок всех разновидностей Яндекс.Маркета в `UrlResolverTests`, тесты разбора HTML с различными пробелами и структурой цен в `YandexMarketScraperTests`.

**Tasks** (tests first, then implementation):
- [x] Write tests: `PricePulse.Tests/Scraping/UrlResolverTests.cs` (тесты для ссылок вида `market.yandex.ru/card?sku=...`, `market.yandex.ru/models/...`, `market.yandex.ru/offer/...`).
- [x] Write tests: `PricePulse.Tests/Scraping/YandexMarketScraperTests.cs` (тесты на парсинг цен с узким неразрывным пробелом `\u202f`, с десятыми/копейками, разбор цен из блока `__PRELOADED_STATE__` / JSON-LD).
- [x] Implement: Обновление `PricePulse.Core/Scraping/UrlResolver.cs`:
  - Расширить `YandexMarketSkuRegex` для извлечения SKU из query-параметров (`sku=...`) и путей (`/card/`, `/models/`, `/offer/`).
- [x] Implement: Обновление `PricePulse.Core/Scraping/YandexMarketScraper.cs`:
  - Заменить ручную очистку строк в `CleanPriceString` на регулярное выражение `Regex.Replace(raw, @"[^\d,\.]", "")` или комплексное удаление всех категорий `CharUnicodeInfo.GetUnicodeCategory(c) == SpaceSeparator`.
  - Добавить извлечение данных из `window.__PRELOADED_STATE__` при отсутствии цены в явных DOM-узлах.
- [x] Verify: `dotnet test --filter FullyQualifiedName~YandexMarket` проходит успешно.

**Exit Conditions**:
- Build Verification:
  - [x] `dotnet build PricePulse.slnx` успешен.
- Functional Verification:
  - [x] Юнит-тесты `UrlResolverTests` и `YandexMarketScraperTests` зеленые.

---

### Phase 3: Ozon Headless Scraping with Playwright
**Objective**: Реализовать надежный сбор цен и наличия Ozon в обход страниц Antibot Challenge с использованием пула контекстов headless Chromium.

**Verification Approach**:
Компонентный тест сервиса браузера с моками/тестовыми страницами, интеграционный тест парсинга живой карточки товара Ozon.

**Tasks** (tests first, then implementation):
- [x] Implement: Добавление пакета `Microsoft.Playwright` в `PricePulse.Core` (или отдельный инфраструктурный проект при необходимости).
- [x] Implement: Создание интерфейса `IOzonBrowserService` и реализации `PlaywrightOzonBrowserService`:
  - Инициализация инстанса `IPlaywright` и `IBrowser` (Singleton).
  - Метод автоматической установки бинарников Chromium при старте через `Microsoft.Playwright.Program.Main(["install", "chromium"])`.
  - Создание изолированного `IBrowserContext` с параметрами маскировки (реалистичный User-Agent, разрешение экрана, navigator.webdriver = undefined).
- [x] Implement: Рефакторинг `OzonScraper.cs`:
  - Использование `IOzonBrowserService` для загрузки страницы Ozon с ожиданием появления селекторов цен (`[data-widget='webPrice']`).
  - Извлечение заголовка, цены, старой цены и статуса наличия.
- [x] Implement: Регистрация `IOzonBrowserService` в `DependencyInjection.cs`.
- [x] Write tests: `PricePulse.Tests/Scraping/OzonScraperTests.cs` (тесты парсинга карточки, проверка обработки таймаутов).
- [x] Verify: `dotnet test --filter FullyQualifiedName~OzonScraperTests` успешен.

**Exit Conditions**:
- Build Verification:
  - [x] `dotnet build PricePulse.slnx` успешен.
- Runtime Verification:
  - [x] При первом запуске `PricePulse.Web` автоматически доустанавливает Chromium без сбоев.
  - [x] Запрос Ozon не блокируется Antibot Challenge страницей и отдает реальную цену.
- Functional Verification:
  - [x] Тесты `OzonScraperTests` проходят успешно.

---

### Phase 4: UI & Telegram Diagnostics and End-to-End Verification
**Objective**: Интегрировать обновленные парсеры в Blazor-интерфейс и Telegram-бота, предоставить пользователю прозрачную обратную связь при сбоях.

**Verification Approach**:
Ручная и интеграционная проверка добавления реальных товаров со всех трех маркетплейсов через Blazor-модалку и Telegram-бота.

**Tasks**:
- [x] Implement: В `PricePulse.Web/Components/AddProductModal.razor` улучшить блок отображения ошибок (отображать конкретную причину: «Маркетплейс временно заблокировал доступ», «Неверная ссылка», «Товар не найден»).
- [x] Implement: В `PricePulse.Web/Services/TelegramBotWorker.cs` отдавать понятные сообщения об ошибках пользователю при неудачном парсинге ссылки.
- [x] Verify: Сквозная проверка добавления ссылок в веб-интерфейсе:
  - Wildberries: проверяется, отображает правильную цену и статус «В наличии».
  - Ozon: загружается через Playwright, получает название, изображение и цену.
  - Яндекс.Маркет: корректно извлекает цену даже с узкими пробелами и ссылками `/card`.

**Exit Conditions**:
- Build Verification:
  - [x] `dotnet build PricePulse.slnx` 0 ошибок, 0 предупреждений.
- Functional Verification:
  - [x] Все интеграционные и модульные тесты `dotnet test` проходят.
  - [x] Товары всех трех площадок успешно добавляются и отслеживаются.

---

## Dependencies
- NuGet: `Microsoft.Playwright` (последняя стабильная версия).
- Зависимости ОС: доступ к сети для автоматической загрузки Chromium Playwright.

## Risks and Mitigations
- **Риск:** Задержка при первом старте приложения из-за загрузки Chromium (~150 МБ).
  - *Митигация:* Выполнять установку асинхронно в фоновом режиме или при первом обращении к Ozon, логируя прогресс.
- **Риск:** Высокое потребление памяти Playwright.
  - *Митигация:* Использовать единый инстанс браузера и переиспользовать/быстро закрывать контексты (`IBrowserContext`).
- **Риск:** Смена структуры API Wildberries или селекторов Ozon.
  - *Митигация:* Комбинированные проверки (`totalQuantity` + `sizes.stocks` + `salePriceU` для WB; Schema.org + OpenGraph + DOM для Ozon).
