namespace TicketPro.Api.Authorization;

public sealed class RbacPolicyService
{
    private static readonly IReadOnlyDictionary<AppRole, HashSet<Permission>> Rules =
        new Dictionary<AppRole, HashSet<Permission>>
        {
            [AppRole.Guest] =
            [
                Permission.ViewPublicEvents,
                Permission.UseCalendar,
                Permission.UseMap,
                Permission.SearchAndFilterEvents,
                Permission.ViewOrganizersAndVenues,
                Permission.RegisterAccount
            ],
            [AppRole.User] =
            [
                Permission.ViewPublicEvents,
                Permission.UseCalendar,
                Permission.UseMap,
                Permission.SearchAndFilterEvents,
                Permission.ViewOrganizersAndVenues,
                Permission.RegisterAccount,
                Permission.RegisterForEvent,
                Permission.ManageOwnRegistrations,
                Permission.ManageFavorites,
                Permission.ManageSubscriptions,
                Permission.ManageNotificationSettings,
                Permission.LeaveFeedback,
                Permission.ReportContent
            ],
            [AppRole.Organizer] =
            [
                Permission.ViewPublicEvents,
                Permission.UseCalendar,
                Permission.UseMap,
                Permission.SearchAndFilterEvents,
                Permission.ViewOrganizersAndVenues,
                Permission.RegisterAccount,
                Permission.RegisterForEvent,
                Permission.ManageOwnRegistrations,
                Permission.ManageFavorites,
                Permission.ManageSubscriptions,
                Permission.ManageNotificationSettings,
                Permission.LeaveFeedback,
                Permission.ReportContent,
                Permission.ManageOwnEvents,
                Permission.SubmitEventsForModeration,
                Permission.ManageEventParticipants,
                Permission.ManageCheckIn,
                Permission.SendParticipantNotifications,
                Permission.ProposeVenues,
                Permission.ExportParticipants,
                Permission.ExportCalendar
            ],
            [AppRole.Admin] =
            [
                Permission.ViewPublicEvents,
                Permission.UseCalendar,
                Permission.UseMap,
                Permission.SearchAndFilterEvents,
                Permission.ViewOrganizersAndVenues,
                Permission.RegisterAccount,
                Permission.RegisterForEvent,
                Permission.ManageOwnRegistrations,
                Permission.ManageFavorites,
                Permission.ManageSubscriptions,
                Permission.ManageNotificationSettings,
                Permission.LeaveFeedback,
                Permission.ReportContent,
                Permission.ManageOwnEvents,
                Permission.SubmitEventsForModeration,
                Permission.ManageEventParticipants,
                Permission.ManageCheckIn,
                Permission.SendParticipantNotifications,
                Permission.ProposeVenues,
                Permission.ExportParticipants,
                Permission.ExportCalendar,
                Permission.ModerateEvents,
                Permission.ModerateReports,
                Permission.BlockAccounts,
                Permission.ModerateCommentsAndMedia,
                Permission.ManageDirectories,
                Permission.ManageVenuesDirectory,
                Permission.AssignRoles,
                Permission.ManageSystemSettings,
                Permission.ViewAuditLog,
                Permission.ViewAnalytics
            ]
        };

    public bool HasPermission(AppRole role, Permission permission) =>
        Rules.TryGetValue(role, out var permissions) && permissions.Contains(permission);

    public IReadOnlyCollection<Permission> GetPermissions(AppRole role) =>
        Rules.TryGetValue(role, out var permissions)
            ? permissions.ToArray()
            : [];
}
