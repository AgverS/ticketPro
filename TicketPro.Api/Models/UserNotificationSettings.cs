namespace TicketPro.Api.Models;

public sealed class UserNotificationSettings
{
    public bool EmailEnabled { get; set; } = true;
    public bool PushEnabled { get; set; }
    public bool TelegramEnabled { get; set; }
    public bool InAppEnabled { get; set; } = true;
    public int ReminderHoursBefore { get; set; } = 24;
    public string TelegramHandle { get; set; } = string.Empty;
}
