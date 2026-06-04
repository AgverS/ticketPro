# Руководство программиста TicketPro

## Стек
- .NET 9
- ASP.NET Core Razor Components (Interactive Server)
- EF Core
- PostgreSQL

## Структура
- `TicketPro.Api/Program.cs` — регистрация сервисов, миграция БД, запуск приложения.
- `TicketPro.Api/Data/AppDbContext.cs` — EF Core context.
- `TicketPro.Api/Services/CityEventsService.cs` — доменная логика платформы.
- `TicketPro.Api/Services/NeuralInsightsService.cs` — интеграция нейросети.
- `TicketPro.Api/Components/Pages/Home.razor` — основной UI.
- `TicketPro.Api/Models/*` — доменные модели, отчетные DTO и настройки.

## Хранение данных
Приложение использует PostgreSQL как основное постоянное хранилище. Состояние платформы разложено по отдельным таблицам:
- `Users`
- `Events`
- `Registrations`
- `Notifications`
- `NotificationSettings`
- `Venues`
- `VenueProposals`
- `Comments`
- `Reviews`
- `Reports`
- `AuditLogEntries`
- `DirectoryEntries`
- `FavoriteEvents`
- `CategorySubscriptions`
- `SystemSettings`

Таблица `PlatformStates` оставлена как совместимый fallback/backup для уже существующих данных. При старте `CityEventsService`:
1. пытается загрузить данные из нормализованных таблиц;
2. если таблицы пусты, читает старый snapshot из `PlatformStates`;
3. раскладывает snapshot по новым таблицам и далее работает уже с ними.

## Конфигурация
Основные настройки находятся в:
- `TicketPro.Api/appsettings.json`
- `TicketPro.Api/appsettings.Development.json`

Обязательная строка подключения:
```json
"ConnectionStrings": {
  "Default": "Host=localhost;Port=5432;Database=ticketpro_db;Username=ticketpro_user;Password=ticketpro_pass"
}
```

Настройка AI:
```json
"Neural": {
  "Enabled": false,
  "BaseUrl": "https://api.openai.com/v1",
  "ApiKey": "",
  "Model": "gpt-4.1-mini"
}
```

Если `Enabled=false` или отсутствует `ApiKey`, используется локальный fallback.

## Запуск
1. Поднять PostgreSQL.
2. Проверить строку подключения.
3. Выполнить:
```bash
dotnet build TicketPro.Api/TicketPro.Api.csproj
dotnet run --project TicketPro.Api/TicketPro.Api.csproj
```

При старте приложение:
- применяет миграции EF Core;
- гарантирует наличие таблицы `PlatformStates`;
- инициализирует `CityEventsService`;
- загружает данные из нормализованных таблиц или переносит их из legacy snapshot;
- при пустой БД создает seed-данные.

## Расширение
Рекомендуемые точки развития:
- заменить URL-вложения на реальную загрузку файлов в файловое хранилище или S3-совместимый storage;
- разбить `Home.razor` на отдельные компоненты по ролям;
- покрыть `CityEventsService` интеграционными тестами на PostgreSQL test container.

## Экспорт в MS Office
- отчеты администратора и список участников организатора экспортируются в двух форматах:
- `CSV` для универсального импорта;
- `Excel XML (SpreadsheetML)` для прямого открытия в Microsoft Excel без сторонних библиотек.

SpreadsheetML формируется в `TicketPro.Api/Services/CityEventsService.cs` методами:
- `BuildAnalyticsSpreadsheetText(...)`;
- `BuildParticipantsSpreadsheetText(...)`.
