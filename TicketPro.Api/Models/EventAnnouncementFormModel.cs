using System.ComponentModel.DataAnnotations;

namespace TicketPro.Api.Models;

public sealed class EventAnnouncementFormModel
{
    [Required(ErrorMessage = "Укажите событие")]
    public int? EventId { get; set; }

    [Required(ErrorMessage = "Введите тему")]
    [MinLength(3, ErrorMessage = "Минимум 3 символа")]
    public string Subject { get; set; } = string.Empty;

    [Required(ErrorMessage = "Введите текст")]
    [MinLength(6, ErrorMessage = "Минимум 6 символов")]
    public string Message { get; set; } = string.Empty;
}
