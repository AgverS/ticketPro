using System.ComponentModel.DataAnnotations;

namespace TicketPro.Api.Models;

public sealed class OrganizerEventDraftFormModel
{
    [Required(ErrorMessage = "Введите название")]
    [MinLength(4, ErrorMessage = "Минимум 4 символа")]
    public string Title { get; set; } = string.Empty;

    [Required(ErrorMessage = "Введите краткое описание")]
    [MinLength(12, ErrorMessage = "Минимум 12 символов")]
    public string ShortDescription { get; set; } = string.Empty;

    [Required(ErrorMessage = "Введите полное описание")]
    [MinLength(20, ErrorMessage = "Минимум 20 символов")]
    public string FullDescription { get; set; } = string.Empty;

    [Required(ErrorMessage = "Укажите категорию")]
    public string Category { get; set; } = "Сообщество";

    [Required(ErrorMessage = "Укажите теги")]
    public string TagsCsv { get; set; } = "город";

    [Required(ErrorMessage = "Укажите район")]
    public string District { get; set; } = string.Empty;

    [Required(ErrorMessage = "Укажите формат")]
    public EventFormat Format { get; set; } = EventFormat.Offline;

    [Required(ErrorMessage = "Укажите возрастное ограничение")]
    public string AgeRestriction { get; set; } = "0+";

    [Required(ErrorMessage = "Укажите доступность")]
    public string AccessibilityLabel { get; set; } = "Базовая доступность";

    [Required(ErrorMessage = "Укажите дату")]
    public DateOnly Date { get; set; } = DateOnly.FromDateTime(DateTime.Today.AddDays(7));

    [Required(ErrorMessage = "Укажите время")]
    public string Time { get; set; } = "18:00";

    [Required(ErrorMessage = "Укажите площадку")]
    public string Place { get; set; } = string.Empty;

    public int? VenueId { get; set; }

    [Range(-90, 90, ErrorMessage = "Широта вне диапазона")]
    public double Latitude { get; set; } = 55.75;

    [Range(-180, 180, ErrorMessage = "Долгота вне диапазона")]
    public double Longitude { get; set; } = 37.61;

    [Range(1, 20000, ErrorMessage = "Лимит мест: 1..20000")]
    public int Capacity { get; set; } = 100;

    [Range(1, 20000, ErrorMessage = "План посещаемости: 1..20000")]
    public int PlannedAttendance { get; set; } = 80;

    [Range(1, 100, ErrorMessage = "Лимит на пользователя: 1..100")]
    public int RegistrationLimitPerUser { get; set; } = 1;

    [Required(ErrorMessage = "Укажите дедлайн регистрации")]
    public DateOnly RegistrationDeadline { get; set; } = DateOnly.FromDateTime(DateTime.Today.AddDays(6));

    public bool IsFree { get; set; } = true;

    [Range(0, 100000, ErrorMessage = "Цена вне диапазона")]
    public decimal Price { get; set; }

    public bool IsRecurring { get; set; }
    public string RecurrenceRule { get; set; } = string.Empty;

    public string ContactInfo { get; set; } = string.Empty;
    public string ExternalLink { get; set; } = string.Empty;
    public string CoverImageUrl { get; set; } = string.Empty;
    public string PosterUrl { get; set; } = string.Empty;
    public string ProgramPdfUrl { get; set; } = string.Empty;
    public string DirectionsSchemeUrl { get; set; } = string.Empty;
    public string VolunteerInstructionsUrl { get; set; } = string.Empty;
    public string GalleryUrlsCsv { get; set; } = string.Empty;

    public bool AllowComments { get; set; } = true;
    public bool AllowReviews { get; set; } = true;
    public bool AllowGroupRegistration { get; set; } = true;
    public bool RequiresApproval { get; set; }
    public bool WaitlistEnabled { get; set; } = true;

    public string ParticipationRules { get; set; } = "Соблюдайте правила площадки.";
    public string CancellationPolicy { get; set; } = "Отмена участия не позднее чем за 24 часа.";
    public string DataPolicy { get; set; } = "Согласие на обработку персональных данных обязательно.";
}
