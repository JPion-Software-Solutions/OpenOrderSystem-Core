// OpenOrderSystem.Core/Ui/Staff/Dashboard/DashboardNav.cs

using OpenOrderSystem.Core.Permissions;
using OpenOrderSystem.Core.Services.Devices;
using OpenOrderSystem.Core.Services.Permissions.Authorization;
using OpenOrderSystem.Core.Services.UI.Nav;
using OpenOrderSystem.Core.Services.UI.Nav.Admin.Interface;
using OpenOrderSystem.Core.Services.UI.Theme.Icons;
using CatalogController = OpenOrderSystem.Core.Ui.Staff.Dashboard.Catalog.CatalogController;
using DevicesController = OpenOrderSystem.Core.Ui.Staff.Dashboard.Devices.DevicesController;
using OosSysController = OpenOrderSystem.Core.Ui.Staff.Dashboard.OosSys.OosSysController;
using OrderingController = OpenOrderSystem.Core.Ui.Staff.Dashboard.Ordering.OrderingController;
using ReportsController = OpenOrderSystem.Core.Ui.Staff.Dashboard.Reports.ReportsController;
using UsersController = OpenOrderSystem.Core.Ui.Staff.Dashboard.Users.UsersController;
using SettingsController = OpenOrderSystem.Core.Ui.Staff.Dashboard.Settings.SettingsController;
using HoursController = OpenOrderSystem.Core.Ui.Staff.Dashboard.Settings.Hours.HoursController;

namespace OpenOrderSystem.Core.Ui.Staff.Dashboard;

/// <summary>
/// Core's nodes in the dashboard menu (<see cref="IAdminNavService"/>), registered once at startup by
/// <c>RunOOS</c>. Add a section's nodes here when its pages are stubbed or built, parents before children, with their
/// keys in <see cref="Keys"/>. If <see cref="Keys"/> grows large, make this class partial and move it to a file of its
/// own.
/// </summary>
public static class DashboardNav
{
    /// <summary>
    /// The keys of core's dashboard menu nodes, which <see cref="Register"/> registers. Name a node by its constant,
    /// in <c>[NavOwner]</c> and anywhere else, rather than by its string.
    /// </summary>
    /// <remarks>
    /// Keys are <c>dashboard.*</c>, one dotted segment per menu level. A node's key doubles as its page's help topic
    /// key (the layout finds a page's help through its nav node), so name a page's help topic after its node.
    /// </remarks>
    public static class Keys
    {
        /// <summary>The dashboard's main page.</summary>
        public const string Home = "dashboard.home";

        /// <summary>The ordering section. Shown when the user can open at least one page in it.</summary>
        public const string Ordering = "dashboard.ordering";

        /// <summary>The orders page: any order, past or present. A placeholder for now.</summary>
        public const string OrderingOrders = "dashboard.ordering.orders";

        /// <summary>The stages page: the stage chain orders move through. A placeholder for now.</summary>
        public const string OrderingStages = "dashboard.ordering.stages";

        /// <summary>The catalog section. Shown when the user can open at least one page in it.</summary>
        public const string Catalog = "dashboard.catalog";

        /// <summary>The products page. A placeholder for now.</summary>
        public const string CatalogProducts = "dashboard.catalog.products";

        /// <summary>The options page: choices customers make for a product. A placeholder for now.</summary>
        public const string CatalogOptions = "dashboard.catalog.options";

        /// <summary>The categories page: the groups products are listed in. A placeholder for now.</summary>
        public const string CatalogCategories = "dashboard.catalog.categories";

        /// <summary>The media page: pictures for products and categories. A placeholder for now.</summary>
        public const string CatalogMedia = "dashboard.catalog.media";

        /// <summary>The promotions page: coupons and discounts. A placeholder for now.</summary>
        public const string CatalogPromotions = "dashboard.catalog.promotions";

        /// <summary>The users section. Shown when the user can open at least one page in it.</summary>
        public const string Users = "dashboard.users";

        /// <summary>The accounts page: the accounts people sign in with. A placeholder for now.</summary>
        public const string UsersAccounts = "dashboard.users.accounts";

        /// <summary>The roles page: roles, their members and their permissions. A placeholder for now.</summary>
        public const string UsersRoles = "dashboard.users.roles";

        /// <summary>The devices section. Shown when the user can open at least one page in it.</summary>
        public const string Devices = "dashboard.devices";

        /// <summary>The terminals page: enrolled staff terminals. A placeholder for now.</summary>
        public const string DevicesTerminals = "dashboard.devices.terminals";

        /// <summary>The printers page. A placeholder for now.</summary>
        public const string DevicesPrinters = "dashboard.devices.printers";

        /// <summary>The print bridges page: the programs that reach the printers. A placeholder for now.</summary>
        public const string DevicesPrintBridges = "dashboard.devices.print-bridges";

        /// <summary>The reports section. Shown when the user can open at least one page in it.</summary>
        public const string Reports = "dashboard.reports";

        /// <summary>The sales report. A placeholder for now.</summary>
        public const string ReportsSales = "dashboard.reports.sales";

        /// <summary>The end of day report. A placeholder for now.</summary>
        public const string ReportsEndOfDay = "dashboard.reports.end-of-day";

        /// <summary>The system section. Shown when the user can open at least one page in it.</summary>
        public const string System = "dashboard.system";

        /// <summary>The email page: delivery settings and templates. A placeholder for now.</summary>
        public const string SystemEmail = "dashboard.system.email";

        /// <summary>The SMS page: text message delivery. A placeholder for now.</summary>
        public const string SystemSms = "dashboard.system.sms";

        /// <summary>The keyring page: stored passwords and keys. A placeholder for now.</summary>
        public const string SystemKeyring = "dashboard.system.keyring";

        /// <summary>The logs page. A placeholder for now.</summary>
        public const string SystemLogs = "dashboard.system.logs";

        /// <summary>The plugins page. A placeholder for now.</summary>
        public const string SystemPlugins = "dashboard.system.plugins";

        /// <summary>The backups page. A placeholder for now.</summary>
        public const string SystemBackups = "dashboard.system.backups";

        /// <summary>The settings section. Shown when the user can open at least one settings page.</summary>
        public const string Settings = "dashboard.settings";

        /// <summary>The business settings page: name, location, address, phone and logo.</summary>
        public const string SettingsBusiness = "dashboard.settings.business";

        /// <summary>
        /// The hours pages: General (time zone, end of day, main hours), Channel hours and Holidays. Their tabs are
        /// pages of their own, owned by this node.
        /// </summary>
        public const string SettingsHours = "dashboard.settings.hours";

        /// <summary>The ordering channels page: the ways customers order, such as online, phone and kiosk.</summary>
        public const string SettingsChannels = "dashboard.settings.channels";

        /// <summary>The taxes and fees page: the tax rates and fees added to orders.</summary>
        public const string SettingsTaxes = "dashboard.settings.taxes";
    }

    /// <summary>Registers core's dashboard nodes.</summary>
    /// <param name="nav">The admin nav registry.</param>
    public static void Register(IAdminNavService nav)
    {
        nav.RegisterNode(new NavNode
        {
            Key = Keys.Home,
            Label = "Dashboard",
            IconKey = IconKeys.Nav.Dashboard,
            Order = 0,
            Target = new ControllerRoute("Dashboard", nameof(DashboardController.Index)),
            Policy = GeneralPermissions.ViewDashboard,
        });


        // The sections, in menu order. Like Settings, a section has no policy of its own: it shows when any page in it
        // is visible. Every page in them is a placeholder for now (Ui/Staff/Shared/_PagePlaceholder.cshtml).
        nav.RegisterNode(new NavNode
        {
            Key = Keys.Ordering,
            Label = "Ordering",
            IconKey = IconKeys.Nav.Orders,
            Order = 100,
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.OrderingOrders,
            ParentKey = Keys.Ordering,
            Label = "Orders",
            Order = 0,
            Target = new ControllerRoute("Ordering", nameof(OrderingController.Orders)),
            Policy = OrderingPermissions.ManageOrders,
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.OrderingStages,
            ParentKey = Keys.Ordering,
            Label = "Stages",
            Order = 10,
            Target = new ControllerRoute("Ordering", nameof(OrderingController.Stages)),
            Policy = OrderingPermissions.ManageStages,
        });

        nav.RegisterNode(new NavNode
        {
            Key = Keys.Catalog,
            Label = "Catalog",
            IconKey = IconKeys.Nav.Catalog,
            Order = 200,
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.CatalogProducts,
            ParentKey = Keys.Catalog,
            Label = "Products",
            Order = 0,
            Target = new ControllerRoute("Catalog", nameof(CatalogController.Products)),
            Policy = CatalogPermissions.ManageCatalog,
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.CatalogOptions,
            ParentKey = Keys.Catalog,
            Label = "Options",
            Order = 10,
            Target = new ControllerRoute("Catalog", nameof(CatalogController.Options)),
            Policy = CatalogPermissions.ManageCatalog,
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.CatalogCategories,
            ParentKey = Keys.Catalog,
            Label = "Categories",
            Order = 20,
            Target = new ControllerRoute("Catalog", nameof(CatalogController.Categories)),
            Policy = CatalogPermissions.ManageCatalog,
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.CatalogMedia,
            ParentKey = Keys.Catalog,
            Label = "Media",
            Order = 30,
            Target = new ControllerRoute("Catalog", nameof(CatalogController.Media)),
            Policy = CatalogPermissions.ManageCatalog,
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.CatalogPromotions,
            ParentKey = Keys.Catalog,
            Label = "Promotions",
            Order = 40,
            Target = new ControllerRoute("Catalog", nameof(CatalogController.Promotions)),
            Policy = CatalogPermissions.ManagePromotions,
        });

        nav.RegisterNode(new NavNode
        {
            Key = Keys.Users,
            Label = "Users",
            IconKey = IconKeys.Nav.Users,
            Order = 300,
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.UsersAccounts,
            ParentKey = Keys.Users,
            Label = "Accounts",
            Order = 0,
            Target = new ControllerRoute("Users", nameof(UsersController.Accounts)),
            Policy = PermissionPolicies.AnyOf(UserPermissions.AccountsPage),
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.UsersRoles,
            ParentKey = Keys.Users,
            Label = "Roles",
            Order = 10,
            Target = new ControllerRoute("Users", nameof(UsersController.Roles)),
            Policy = UserPermissions.ManageRoles,
        });

        nav.RegisterNode(new NavNode
        {
            Key = Keys.Devices,
            Label = "Devices",
            IconKey = IconKeys.Nav.Devices,
            Order = 400,
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.DevicesTerminals,
            ParentKey = Keys.Devices,
            Label = "Terminals",
            Order = 0,
            Target = new ControllerRoute("Devices", nameof(DevicesController.Terminals)),
            Policy = DevicePermissions.Manage,
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.DevicesPrinters,
            ParentKey = Keys.Devices,
            Label = "Printers",
            Order = 10,
            Target = new ControllerRoute("Devices", nameof(DevicesController.Printers)),
            Policy = DevicePermissions.Manage,
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.DevicesPrintBridges,
            ParentKey = Keys.Devices,
            Label = "Print bridges",
            Order = 20,
            Target = new ControllerRoute("Devices", nameof(DevicesController.PrintBridges)),
            Policy = DevicePermissions.Manage,
        });

        nav.RegisterNode(new NavNode
        {
            Key = Keys.Reports,
            Label = "Reports",
            IconKey = IconKeys.Nav.Reports,
            Order = 500,
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.ReportsSales,
            ParentKey = Keys.Reports,
            Label = "Sales",
            Order = 0,
            Target = new ControllerRoute("Reports", nameof(ReportsController.Sales)),
            Policy = GeneralPermissions.ViewBusinessReports,
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.ReportsEndOfDay,
            ParentKey = Keys.Reports,
            Label = "End of day",
            Order = 10,
            Target = new ControllerRoute("Reports", nameof(ReportsController.EndOfDay)),
            Policy = GeneralPermissions.ViewBusinessReports,
        });

        nav.RegisterNode(new NavNode
        {
            Key = Keys.System,
            Label = "System",
            IconKey = IconKeys.Nav.System,
            Order = 900,
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.SystemEmail,
            ParentKey = Keys.System,
            Label = "Email",
            Order = 0,
            Target = new ControllerRoute("OosSys", nameof(OosSysController.Email)),
            Policy = SystemPermissions.ManageSystem,
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.SystemSms,
            ParentKey = Keys.System,
            Label = "SMS",
            Order = 10,
            Target = new ControllerRoute("OosSys", nameof(OosSysController.Sms)),
            Policy = SystemPermissions.ManageSystem,
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.SystemKeyring,
            ParentKey = Keys.System,
            Label = "Keyring",
            Order = 20,
            Target = new ControllerRoute("OosSys", nameof(OosSysController.Keyring)),
            Policy = SystemPermissions.ManageSystem,
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.SystemLogs,
            ParentKey = Keys.System,
            Label = "Logs",
            Order = 30,
            Target = new ControllerRoute("OosSys", nameof(OosSysController.Logs)),
            Policy = SystemPermissions.ManageSystem,
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.SystemPlugins,
            ParentKey = Keys.System,
            Label = "Plugins",
            Order = 40,
            Target = new ControllerRoute("OosSys", nameof(OosSysController.Plugins)),
            Policy = SystemPermissions.ManageSystem,
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.SystemBackups,
            ParentKey = Keys.System,
            Label = "Backups",
            Order = 50,
            Target = new ControllerRoute("OosSys", nameof(OosSysController.Backups)),
            Policy = SystemPermissions.ManageSystem,
        });

        // Settings goes last. It has no policy of its own: it shows when any page in it is visible.
        nav.RegisterNode(new NavNode
        {
            Key = Keys.Settings,
            Label = "Settings",
            IconKey = IconKeys.Nav.Settings,
            Order = 1000,
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.SettingsBusiness,
            ParentKey = Keys.Settings,
            Label = "Business",
            Order = 0,
            Target = new ControllerRoute("Settings", nameof(SettingsController.Business)),
            Policy = GeneralPermissions.ManageBusinessSettings,
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.SettingsHours,
            ParentKey = Keys.Settings,
            Label = "Hours",
            Order = 10,
            Target = new ControllerRoute("Hours", nameof(HoursController.Index)),
            Policy = GeneralPermissions.ManageStoreHours,
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.SettingsChannels,
            ParentKey = Keys.Settings,
            Label = "Channels",
            Order = 20,
            Target = new ControllerRoute("Settings", nameof(SettingsController.Channels)),
            Policy = GeneralPermissions.ManageOrderChannels,
        });
        nav.RegisterNode(new NavNode
        {
            Key = Keys.SettingsTaxes,
            ParentKey = Keys.Settings,
            Label = "Taxes & fees",
            Order = 30,
            Target = new ControllerRoute("Settings", nameof(SettingsController.Taxes)),
            Policy = GeneralPermissions.ManageTaxesAndFees,
        });
    }
}
