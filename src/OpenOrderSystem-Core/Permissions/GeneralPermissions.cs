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

    [Permission(
        "Manage Business Settings",
        "Lets the user change the business's name, location, address, phone number and logo, which customers see " +
        "and which appear on receipts and staff screens.",
        DefaultRoles = [OosRoles.Admin, OosRoles.Manager])]
    public const string ManageBusinessSettings = "settings.business";

    [Permission(
        "Manage Store Hours",
        "Lets the user change the store's weekly hours, its special dates (holidays, short days) and when the " +
        "business day ends. Orders can only be placed while the store is open.",
        DefaultRoles = [OosRoles.Admin, OosRoles.Manager])]
    public const string ManageStoreHours = "settings.hours";

    // Separate from ManageStoreHours: a channel schedule changes when an ordering channel (such as online ordering)
    // takes orders, which is usually an owner's decision rather than a shift manager's.
    [Permission(
        "Manage Channel Schedules",
        "Lets the user add, change and remove schedules for particular ordering channels, such as online ordering " +
        "that stops before the store closes. Also needs Manage Store Hours to open the page.",
        DefaultRoles = [OosRoles.Admin])]
    public const string ManageChannelSchedules = "settings.hours.channels";

    // Admin only, like ManageChannelSchedules: turning a channel off stops a whole way of ordering.
    [Permission(
        "Manage Ordering Channels",
        "Lets the user change the ways customers can order, such as online ordering, phone orders and kiosks: " +
        "their names and whether each one takes orders.",
        DefaultRoles = [OosRoles.Admin])]
    public const string ManageOrderChannels = "settings.channels";

    // Admin only: taxes and fees change what every customer pays.
    [Permission(
        "Manage Taxes and Fees",
        "Lets the user change the tax rates and fees added to orders, and which products they apply to.",
        DefaultRoles = [OosRoles.Admin])]
    public const string ManageTaxesAndFees = "settings.taxes";

    [Permission(
        "Allow User Themes",
        "Allows users to manage their own themes for their profile. When not granted, the user will be unable " +
        "to modify their own theme and forced to use whatever default theme is set by the administrator.",
        DefaultRoles = [OosRoles.Admin, OosRoles.Manager, OosRoles.Staff]
        )]
    public const string UserAllowThemeChange = "themes.change";
}
