namespace TicketPro.Api.Models;

public sealed class SystemSettingsModel
{
    public int MaxFileUploadMb { get; set; } = 15;
    public int AntiSpamMaxCommentsPerHour { get; set; } = 8;
    public bool AllowScheduledPublishing { get; set; } = true;
    public string EventApprovedTemplate { get; set; } = "Ваше событие одобрено и опубликовано.";
    public string EventRejectedTemplate { get; set; } = "Событие отклонено. Проверьте замечания модератора.";
    public string EventRescheduledTemplate { get; set; } = "Событие перенесено, проверьте новую дату.";
    public string EventCancelledTemplate { get; set; } = "Событие отменено организатором.";
}
