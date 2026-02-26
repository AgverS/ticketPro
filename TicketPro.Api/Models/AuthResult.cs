namespace TicketPro.Api.Models;

public sealed record AuthResult(bool Success, string Message, UserAccount? User);
