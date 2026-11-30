---
task_list_id: plan-2026-11-11-pricepulse-mvp
---

# Implementation Plan: PricePulse MVP (Stage 0 + Stage 1)

## Overview
Реализация первой рабочей версии сервиса мониторинга цен PricePulse на платформе .NET 10 / C# 13. Система включает сбор цен и наличия с трех ключевых маркетплейсов (Wildberries, Ozon, Яндекс.Маркет), сохранение истории в реляционную БД через EF Core (SQLite для локальной разработки, PostgreSQL для продакшена), фоновый мониторинг с дедупликацией снимков, Telegram-бота для алертов и разовых проверок, а также интерактивный веб-кабинет на ASP.NET Core Blazor.

## Context
- Функциональный бэклог и требования: [docs/notes.md](file:///D:/Dev/vibe/PricePulse/docs/notes.md)
- Архитектурный анализ и исследование: [docs/brainstorms/2026-11-09-pricepulse-architecture-roadmap.md](file:///D:/Dev/vibe/PricePulse/docs/brainstorms/2026-11-09-pricepulse-architecture-roadmap.md)
- Текущее состояние репозитория: пустой проект, установленный .NET SDK 10.0.114.

## Design Decision
1. **Топология процессов:** Модульный монолит в рамках одного исполняемого приложения ASP.NET Core (`PricePulse.Web`). Фоновые задачи сбора цен (`PriceMonitorWorker`) и взаимодействия с Telegram (`TelegramBotWorker`) запускаются как встроенные `BackgroundService`. Это устраняет необходимость в сложной оркестрации контейнеров на раннем этапе, сохраняя возможность быстрого выделения в отдельные микросервисы в будущем.
2. **Слой данных:** EF Core с абстракцией провайдера. По умолчанию используется SQLite (`pricepulse.db`) для немедленной автономной разработки и тестов без Docker. Подключение к PostgreSQL активируется простой настройкой строки подключения в `appsettings.json`.
3. **Парсинг:** Прямые HTTP-запросы к CDN API для Wildberries (`basket-*.wb.ru`), специализированные HTTP-клиенты с эмуляцией заголовков для Ozon и Яндекс.Маркета, встроенный механизм разворачивания коротких ссылок (`market.yandex.ru/cc/...`, `ozon.ru/t/...`).

---

## Implementation Phases

### Phase 1: Solution Skeleton & Data Access Layer
**Objective**: Создать структуру решения .NET, доменные сущности, контекст базы данных EF Core и миграции для хранения отслеживаемых товаров, истории цен и правил уведомлений.

**Verification Approach**:
Создание тестового проекта xUnit, проверка инициализации БД, применения миграций и корректности сохранения и чтения связанных сущностей (`TrackedItem` -> `PriceSnapshot` -> `NotificationRule`).

**Tasks** (tests first, then implementation):
- [x] Write tests: `PricePulse.Tests/Data/DbContextTests.cs` (проверка создания базы данных, добавление пользователя, создание товара с несколькими снимками цен, каскадные связи).
- [x] Implement: Создать решение `PricePulse.slnx` и проекты:
  - `PricePulse.Core` (Class Library: доменные сущности, интерфейсы, EF Core DbContext).
  - `PricePulse.Web` (ASP.NET Core Web App с поддержкой Blazor).
  - `PricePulse.Tests` (xUnit проект с FluentAssertions и Microsoft.EntityFrameworkCore.Sqlite).
- [x] Implement: Сущности в `PricePulse.Core/Domain/Entities/`:
  - `User` (Id, Email, TelegramChatId, CreatedAt).
  - `TrackedItem` (Id, UserId, Title, Url, CanonicalUrl, Marketplace, Sku, ImageUrl, CurrentPrice, OriginalPrice, InStock, IsActive, CreatedAt, LastCheckedAt).
  - `PriceSnapshot` (Id, TrackedItemId, Price, OriginalPrice, InStock, RawJson, RecordedAt).
  - `NotificationRule` (Id, TrackedItemId, TargetPrice, PercentDropThreshold, NotifyOnInStock, IsActive).
  - `AlertHistory` (Id, TrackedItemId, UserId, TriggeredPrice, Message, SentAt, Channel, IsSuccessful).
- [x] Implement: `PricePulseDbContext` в `PricePulse.Core/Data/` с конфигурацией отношений и индексов (индекс по `TrackedItemId + RecordedAt` для быстрого построения графиков).
- [x] Implement: Фабрика подключений с поддержкой SQLite (`Data Source=pricepulse.db`) и PostgreSQL (`Npgsql.EntityFrameworkCore.PostgreSQL`).
- [x] Verify: `dotnet test --filter DbContextTests` завершается успешно.

**Exit Conditions**:
- Build Verification:
  - [x] `dotnet build PricePulse.slnx` завершается с 0 ошибок и 0 предупреждений.
- Runtime Verification:
  - [x] Автоматическая инициализация схемы базы данных при старте приложения без исключений.
- Functional Verification:
  - [x] `dotnet test` проходит успешно для всех тестов слоя данных.

---

### Phase 2: Marketplace Scraping Engine (WB, Ozon, Yandex Market)
**Objective**: Реализовать отказоустойчивые адаптеры для сбора цены, скидок и статуса наличия с Wildberries, Ozon и Яндекс.Маркета с поддержкой разворачивания коротких ссылок.

**Verification Approach**:
Модульные тесты с моками сетевых ответов для каждого маркетплейса + интеграционные тесты с реальными тестовыми ссылками для проверки разбора структуры цен и наличия.

**Tasks** (tests first, then implementation):
- [x] Write tests: `PricePulse.Tests/Scraping/UrlResolverTests.cs` (проверка нормализации ссылок, определение площадки по домену, раскрытие редиректов коротких ссылок).
- [x] Write tests: `PricePulse.Tests/Scraping/WildberriesScraperTests.cs` (разбор JSON из CDN `basket-*.wb.ru`, расчет цен в рублях из копеек, статус наличия).
- [x] Write tests: `PricePulse.Tests/Scraping/OzonScraperTests.cs` (извлечение цены с Ozon-картой и базовой цены).
- [x] Write tests: `PricePulse.Tests/Scraping/YandexMarketScraperTests.cs` (извлечение цены с Пэй и базовой цены).
- [x] Implement: `IUrlResolver` в `PricePulse.Core/Scraping/UrlResolver.cs` с определением перечисления `MarketplaceType` (Wildberries, Ozon, YandexMarket) и разворачиванием ссылок через `HttpClient` (обработка заголовков `Location`).
- [x] Implement: Интерфейс `IMarketplaceScraper` и модель результата `ScrapedProductInfo` (Title, CurrentPrice, OriginalPrice, InStock, ImageUrl, Sku, RawData).
- [x] Implement: `WildberriesScraper` с расчетом корзины по формуле `vol = nmId / 100000`, `part = nmId / 1000` и запросом к `https://basket-{i}.wb.ru/vol{vol}/part{part}/{nmId}/info/ru/card.json`.
- [x] Implement: `OzonScraper` с эмуляцией браузерных заголовков и извлечением данных карточки.
- [x] Implement: `YandexMarketScraper` с извлечением параметров цены и наличия.
- [x] Implement: `ScraperFactory` для выбора нужного парсера по типу маркетплейса.
- [x] Verify: `dotnet test --filter FullyQualifiedName~Scraping` завершается успешно.

**Exit Conditions**:
- Build Verification:
  - [x] `dotnet build PricePulse.sln` успешен.
- Runtime Verification:
  - [x] HttpClientFactory корректно инжектирует типизированные клиенты с таймаутами и обработкой переадресаций.
- Functional Verification:
  - [x] Тесты парсеров всех трех площадок и тесты раскрытия ссылок проходят успешно.

---

### Phase 3: Background Price Monitoring Engine
**Objective**: Разработать фоновую службу регулярного опроса цен по расписанию, дедупликацию снимков и движок проверки триггеров для отправки уведомлений.

**Verification Approach**:
Юнит-тесты на логику дедупликации (снимок не пишется, если цена не изменилась) и проверку условий правил уведомлений (целевая цена, появление в наличии).

**Tasks** (tests first, then implementation):
- [x] Write tests: `PricePulse.Tests/Monitoring/RuleEvaluatorTests.cs` (проверка условий: цена упала ниже целевой, цена снизилась на X%, товар снова появился в наличии, цена выросла).
- [x] Write tests: `PricePulse.Tests/Monitoring/SnapshotDeduplicationTests.cs` (проверка отсутствия повторной записи одинаковых цен).
- [x] Implement: `IPriceAlertChannel` на базе `System.Threading.Channels.Channel<PriceAlertEvent>` для асинхронной передачи алертов между сервисом мониторинга и сервисом отправки сообщений.
- [x] Implement: `PriceMonitorWorker : BackgroundService` в `PricePulse.Web/Services/`:
  - Получение активных товаров с истекшим интервалом обновления (`LastCheckedAt + Interval <= Now`).
  - Опрос маркетплейса через соответствующий `IMarketplaceScraper`.
  - Сравнение с последним снимком: если цена или статус наличия изменились, сохранение новой записи `PriceSnapshot` и обновление `CurrentPrice` в `TrackedItem`.
  - Оценка правил `NotificationRule` и публикация события в `IPriceAlertChannel` при совпадении критериев.
- [x] Implement: Настройка интервала проверки в конфигурации (по умолчанию 60 минут, для тестов настраиваемый).
- [x] Verify: Запуск фонового сервиса в тестовом сценарии, эмуляция изменения цены и фиксация события в канале.

**Exit Conditions**:
- Build Verification:
  - [x] `dotnet build PricePulse.sln` проходит без ошибок.
- Runtime Verification:
  - [x] Воркер стартует в составе веб-приложения и логирует цикл опроса без исключений.
- Functional Verification:
  - [x] Юнит-тесты `RuleEvaluatorTests` и `SnapshotDeduplicationTests` зеленые.

---

### Phase 4: Telegram Bot Worker
**Objective**: Реализовать фоновый сервис Telegram-бота для регистрации пользователей, привязки чата, мгновенной разовой проверки цен по ссылке и отправки уведомлений о снижении цен.

**Verification Approach**:
Тесты формата сообщений и команд бота, интеграционная проверка отправки алерта из очереди сообщений.

**Tasks** (tests first, then implementation):
- [x] Write tests: `PricePulse.Tests/Bot/MessageFormatterTests.cs` (проверка генерации красивых карточек уведомлений: старая цена, новая цена, размер скидки, прямая ссылка).
- [x] Implement: Регистрация пакета `Telegram.Bot`.
- [x] Implement: `TelegramBotWorker : BackgroundService` в `PricePulse.Web/Services/`:
  - Запуск в режиме Long Polling (или отключенном режиме, если токен не задан в конфиге).
  - Обработка команды `/start` с генерацией приветствия и инструкции.
  - Обработка входящих ссылок на WB, Ozon и Я.Маркет: разовый парсинг "на лету" и ответ с текущей ценой, наличием и кнопкой "Следить".
- [x] Implement: `TelegramNotificationConsumer : BackgroundService` для вычитывания событий из `IPriceAlertChannel` и отправки сообщений пользователям с кнопками перехода в магазин.
- [x] Implement: Защита от спама и соблюдение лимитов Telegram Bot API (до 30 сообщений в секунду).
- [x] Verify: Проверка формирования разметки сообщений и обработки входящих команд.

**Exit Conditions**:
- Build Verification:
  - [x] `dotnet build PricePulse.sln` успешен.
- Runtime Verification:
  - [x] Бот безопасно запускается при наличии токена или выдает предупреждение в лог без падения всего сервиса, если токен пустой.
- Functional Verification:
  - [x] Тесты форматирования сообщений проходят успешно.

---

### Phase 5: Blazor Web Cabinet
**Objective**: Создать интерактивный веб-интерфейс на ASP.NET Core Blazor для управления отслеживаемыми товарами, добавления новых позиций и просмотра графиков истории цен.

**Verification Approach**:
Компонентные тесты рендеринга Razor-страниц (bUnit) и ручная проверка браузерного интерфейса.

**Tasks** (tests first, then implementation):
- [x] Write tests: `PricePulse.Tests/Web/Components/TrackedItemCardTests.cs` (проверка отображения названия, цены, индикатора наличия и маркетплейса).
- [x] Implement: Главный layout и навигация в стиле современного дашборда (акцент на читаемость, адаптивность под мобильные устройства).
- [x] Implement: Страница дашборда (`Pages/Index.razor`):
  - Сводка: количество активных товаров, количество товаров со снизившейся ценой.
  - Таблица/карточки отслеживаемых товаров с логотипом маркетплейса, фото, текущей и начальной ценой.
- [x] Implement: Форма добавления товара (`Components/AddProductModal.razor`):
  - Поле ввода URL или артикула.
  - Автоматическое определение площадки и раскрытие коротких ссылок.
  - Предпросмотр товара перед сохранением (название, фото, текущая цена).
  - Ввод целевой цены для уведомления.
- [x] Implement: Компонент графика истории цен (`Components/PriceChart.razor`):
  - Построение линии динамики цены по времени на базе записей `PriceSnapshot` (Chart.js / ApexCharts / SVG).
  - Отображение точек фиксации цены, минимального и среднего значения.
- [x] Implement: Действия над товаром: пауза отслеживания, изменение целевой цены, удаление.
- [x] Verify: `dotnet run --project PricePulse.Web`, переход в браузере на `http://localhost:5000` и интерактивная работа интерфейса.

**Exit Conditions**:
- Build Verification:
  - [x] `dotnet build PricePulse.sln` успешен.
- Runtime Verification:
  - [x] Веб-сервер запускается, страница кабинета отдает код 200 OK без JavaScript ошибок в консоли.
- Functional Verification:
  - [x] Добавление тестового товара отображает его в таблице, график рендерит историю снимков.

---

### Phase 6: End-to-End Integration & Verification
**Objective**: Провести сквозную проверку взаимодействия всех подсистем в реальном сценарии использования.

**Verification Approach**:
Сквозной интеграционный сценарий:
1. Добавление товара через Blazor-интерфейс.
2. Инициализация первого снимка цены парсером.
3. Эмуляция изменения цены / фиксация реального изменения фоновым воркером.
4. Проверка записи в БД.
5. Проверка генерации алерта и его доставки в Telegram-канал.

**Tasks**:
- [x] Write tests: `PricePulse.Tests/Integration/EndToEndFlowTests.cs` (полный цикл от создания задачи до генерации алерта через внутренний канал).
- [x] Implement: Доработка конфигурационных файлов (`appsettings.json`, `appsettings.Development.json`) с примерами переменных окружения.
- [x] Implement: Документация по быстрому запуску в `README.md` (настройка токена бота, запуск `dotnet run`, конфигурация прокси).
- [x] Verify: Запуск решения командой `dotnet run --project PricePulse.Web` и ручная верификация сквозного сценария.

**Exit Conditions**:
- Build Verification:
  - [x] `dotnet build PricePulse.sln` успешен с 0 ошибок.
- Runtime Verification:
  - [x] Единый процесс запускает веб-сервер, воркер мониторинга и Telegram-бота без сбоев.
- Functional Verification:
  - [x] Все модульные и интеграционные тесты проходят: `dotnet test PricePulse.sln`.

---

## Dependencies
- `.NET SDK 10.0.114`
- `Microsoft.EntityFrameworkCore.Sqlite` (для локальной БД)
- `Npgsql.EntityFrameworkCore.PostgreSQL` (для продакшена)
- `Telegram.Bot` (версия 19+)
- `FluentAssertions` & `bUnit` (для тестов)

## Risks and Mitigations
- **Блокировки Ozon / Яндекс.Маркет:** Выделение интерфейса парсера позволяет подключать прокси или обновлять сессионные заголовки без изменения бизнес-логики сервиса.
- **Пустой токен Telegram-бота при первом запуске:** Сервер запускается в деградированном режиме (Web-интерфейс и локальный мониторинг работают, бот логирует статус ожидания токена).
- **Сбои отдельных карточек:** Ошибки парсинга конкретного товара логируются и увеличивают счетчик ошибок, не останавливая общий цикл обхода остальных товаров.
