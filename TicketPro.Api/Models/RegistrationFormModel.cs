using System.ComponentModel.DataAnnotations;

namespace TicketPro.Api.Models;

public sealed class RegistrationFormModel
{
    [Required(ErrorMessage = "Введите имя")]
    [MinLength(2, ErrorMessage = "Имя должно содержать минимум 2 символа")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Введите email")]
    [EmailAddress(ErrorMessage = "Неверный формат email")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Выберите событие")]
    public int? EventId { get; set; }

    [Range(1, 10, ErrorMessage = "Размер группы: от 1 до 10")]
    public int GroupSize { get; set; } = 1;

    [MinLength(2, ErrorMessage = "Ответ слишком короткий")]
    public string CustomAnswer { get; set; } = string.Empty;

    public bool ConsentAccepted { get; set; }
}
