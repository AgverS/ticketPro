namespace TicketPro.Api.Models;

public sealed class UserNotificationSettingsRecord
{
    public string Email { get; set; } = string.Empty;
    public bool EmailEnabled { get; set; } = true;
    public bool PushEnabled { get; set; }
    public bool TelegramEnabled { get; set; }
    public bool InAppEnabled { get; set; } = true;
    public int ReminderHoursBefore { get; set; } = 24;
    public string TelegramHandle { get; set; } = string.Empty;
}

public sealed class UserFavoriteEvent
{
    public string UserEmail { get; set; } = string.Empty;
    public int EventId { get; set; }
}

public sealed class UserCategorySubscription
{
    public string UserEmail { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
}

public sealed class DirectoryEntry
{
    public string Type { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}

public sealed class SystemSettingsRecord
{
    public int Id { get; set; }
    public int MaxFileUploadMb { get; set; } = 15;
    public int AntiSpamMaxCommentsPerHour { get; set; } = 8;
    public bool AllowScheduledPublishing { get; set; } = true;
    public string EventApprovedTemplate { get; set; } = "Ваше событие одобрено и опубликовано.";
    public string EventRejectedTemplate { get; set; } = "Событие отклонено. Проверьте замечания модератора.";
    public string EventRescheduledTemplate { get; set; } = "Событие перенесено, проверьте новую дату.";
    public string EventCancelledTemplate { get; set; } = "Событие отменено организатором.";
}
