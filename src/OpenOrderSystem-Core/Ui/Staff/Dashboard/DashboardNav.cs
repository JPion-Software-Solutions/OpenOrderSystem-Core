// OpenOrderSystem.Core/Ui/Staff/Dashboard/DashboardNav.cs

using OpenOrderSystem.Core.Permissions;
using OpenOrderSystem.Core.Services.UI.Nav;
using OpenOrderSystem.Core.Services.UI.Nav.Admin.Interface;
using OpenOrderSystem.Core.Services.UI.Theme.Icons;
using SettingsController = OpenOrderSystem.Core.Ui.Staff.Dashboard.Settings.SettingsController;
using HoursController = OpenOrderSystem.Core.Ui.Staff.Dashboard.Settings.Hours.HoursController;

namespace OpenOrderSystem.Core.Ui.Staff.Dashboard;

/// <summary>
/// Core's nodes in the dashboard menu (<see cref="IAdminNavService"/>), registered once at startup by
/// <c>RunOOS</c>. Add a section's nodes here when its pages are built, parents before children.
/// </summary>
/// <remarks>
/// Keys are <c>dashboard.*</c>. A node's key doubles as its page's help topic key (the layout looks a page's help
/// up by its nav node), so name a page's help topic after its node.
/// </remarks>
public static class DashboardNav
{
    /// <summary>The dashboard's main page.</summary>
    public const string Home = "dashboard.home";

    /// <summary>The settings section. Shown when the user can open at least one settings page.</summary>
    public const string Settings = "dashboard.settings";

    /// <summary>The business settings page: name, location, address, phone and logo.</summary>
    public const string SettingsBusiness = "dashboard.settings.business";

    /// <summary>
    /// The hours pages: General (time zone, end of day, main hours), Channel hours and Holidays. Their tabs are pages
    /// of their own, owned by this node.
    /// </summary>
    public const string SettingsHours = "dashboard.settings.hours";

    /// <summary>Registers core's dashboard nodes.</summary>
    /// <param name="nav">The admin nav registry.</param>
    public static void Register(IAdminNavService nav)
    {
        nav.RegisterNode(new NavNode
        {
            Key = Home,
            Label = "Dashboard",
            IconKey = IconKeys.Nav.Dashboard,
            Order = 0,
            Target = new ControllerRoute("Dashboard", nameof(DashboardController.Index)),
            Policy = GeneralPermissions.ViewDashboard,
        });

        // Settings goes last. It has no policy of its own: it shows when any page in it is visible.
        nav.RegisterNode(new NavNode
        {
            Key = Settings,
            Label = "Settings",
            IconKey = IconKeys.Nav.Settings,
            Order = 1000,
        });
        nav.RegisterNode(new NavNode
        {
            Key = SettingsBusiness,
            ParentKey = Settings,
            Label = "Business",
            Order = 0,
            Target = new ControllerRoute("Settings", nameof(SettingsController.Business)),
            Policy = GeneralPermissions.ManageBusinessSettings,
        });
        nav.RegisterNode(new NavNode
        {
            Key = SettingsHours,
            ParentKey = Settings,
            Label = "Hours",
            Order = 10,
            Target = new ControllerRoute("Hours", nameof(HoursController.Index)),
            Policy = GeneralPermissions.ManageStoreHours,
        });
    }
}
