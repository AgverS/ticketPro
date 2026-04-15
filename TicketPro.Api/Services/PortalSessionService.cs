using TicketPro.Api.Authorization;
using TicketPro.Api.Models;

namespace TicketPro.Api.Services;

public sealed class PortalSessionService
{
    public event Action? Changed;

    public UserAccount? CurrentUser { get; private set; }

    public bool IsAuthenticated => CurrentUser is not null;

    public AppRole CurrentRole => CurrentUser?.Role ?? AppRole.Guest;

    public string CurrentEmail => CurrentUser?.Email ?? string.Empty;

    public string CurrentName => CurrentUser?.Name ?? "Гость";

    public void SignIn(UserAccount user)
    {
        CurrentUser = user;
        Changed?.Invoke();
    }

    public void SignOut()
    {
        CurrentUser = null;
        Changed?.Invoke();
    }

    public string GetDashboardUrl() => CurrentRole switch
    {
        AppRole.User => "/cabinet/user",
        AppRole.Organizer => "/cabinet/organizer",
        AppRole.Admin => "/cabinet/admin",
        _ => "/login"
    };
}
