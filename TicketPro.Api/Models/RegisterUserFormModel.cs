using System.ComponentModel.DataAnnotations;
using TicketPro.Api.Authorization;

namespace TicketPro.Api.Models;

public sealed class RegisterUserFormModel
{
    [Required(ErrorMessage = "Введите имя")]
    [MinLength(2, ErrorMessage = "Минимум 2 символа")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Введите email")]
    [EmailAddress(ErrorMessage = "Неверный формат email")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Введите пароль")]
    [MinLength(6, ErrorMessage = "Минимум 6 символов")]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = "Подтвердите пароль")]
    [Compare(nameof(Password), ErrorMessage = "Пароли не совпадают")]
    public string ConfirmPassword { get; set; } = string.Empty;

    public AppRole RequestedRole { get; set; } = AppRole.User;
}
