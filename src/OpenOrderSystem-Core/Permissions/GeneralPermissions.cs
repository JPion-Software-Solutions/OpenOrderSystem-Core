using OpenOrderSystem.Core.Services.Permissions;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;

namespace OpenOrderSystem.Core.Permissions;

/// <summary>
/// General permissions used across the system, rather than by one feature.
/// </summary>
public class GeneralPermissions : IPermissionSet
{
    [Permission(
        "View Dashboard",
        "Lets the user open the staff dashboard.",
        DefaultRoles = [OosRoles.Admin, OosRoles.Manager, OosRoles.Staff])]
    public const string ViewDashboard = "dashboard.view";

    // Separate from ViewDashboard so staff can use the dashboard without seeing sales figures
    // unless an admin grants this.
    [Permission(
        "View Business Reports",
        "Lets the user see sales, revenue and other business performance figures, on the dashboard and in reports.",
        DefaultRoles = [OosRoles.Admin, OosRoles.Manager])]
    public const string ViewBusinessReports = "reports.view";
}
