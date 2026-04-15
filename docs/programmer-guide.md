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
Приложение использует таблицу `PlatformStates` в PostgreSQL. В ней хранится JSON-снимок платформы:
- пользователи;
- события;
- регистрации;
- уведомления;
- площадки;
- справочники;
- отзывы, комментарии, жалобы;
- аудит;
- системные настройки.

Такой подход позволяет сохранить существующую бизнес-логику `CityEventsService` и одновременно обеспечить постоянное хранение.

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
- загружает сохраненное состояние или создает seed-данные.

## Расширение
Рекомендуемые точки развития:
- вынести `CityEventsService` из snapshot-подхода в нормализованные таблицы;
- заменить URL-вложения на реальную загрузку файлов в файловое хранилище или S3-совместимый storage;
- разбить `Home.razor` на отдельные компоненты по ролям;
- покрыть `CityEventsService` интеграционными тестами на PostgreSQL test container.
