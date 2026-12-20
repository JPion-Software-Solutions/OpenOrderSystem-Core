using OpenOrderSystem.Core.Services.UI.Nav;
using OpenOrderSystem.Core.Services.UI.Nav.Admin;
using OpenOrderSystem.Core.Services.UI.Nav.Admin.Interface;
using OpenOrderSystem.Core.Services.UI.Theme.Icons;

namespace OpenOrderSystem.Core.Ui.Dev.LayoutTest;

/// <summary>
/// The layout test pages' own nav menu, pointing at <see cref="LayoutTestController"/>. It covers every shape the
/// dashboard renders: top-level links, a top-level submenu, a nested submenu (context popover), an external link
/// and a form link.
/// </summary>
/// <remarks>
/// A registry of its own, not the admin one, so the test nodes never show in the real dashboard menu.
/// <see cref="LayoutTestController"/> hands it to the layout through <c>DashboardLayoutData.NavService</c>.
/// </remarks>
public static class LayoutTestNav
{
    private const string Controller = "LayoutTest";
    private const string Prefix = "dev-layout:";

    /// <summary>The test menu, built on first use.</summary>
    public static IAdminNavService Menu => _menu.Value;

    private static readonly Lazy<IAdminNavService> _menu = new(() =>
    {
        var nav = new AdminNavService();
        Register(nav);
        return nav;
    });

    private static void Register(IAdminNavService nav)
    {
        // Top-level link.
        nav.RegisterNode(new NavNode
        {
            Key = Prefix + "overview", Label = "Overview", IconKey = IconKeys.Nav.Dashboard, Order = 0,
            Target = new ControllerRoute(Controller, "Index"),
        });

        // Top-level submenu, with a nested submenu that opens as a popover.
        nav.RegisterNode(new NavNode { Key = Prefix + "orders", Label = "Orders", IconKey = IconKeys.Nav.Orders, Order = 10 });
        nav.RegisterNode(new NavNode
        {
            Key = Prefix + "article", ParentKey = Prefix + "orders", Label = "Long article", Order = 0,
            Target = new ControllerRoute(Controller, "Article"),
        });
        nav.RegisterNode(new NavNode
        {
            Key = Prefix + "table", ParentKey = Prefix + "orders", Label = "Wide table", Order = 1,
            Target = new ControllerRoute(Controller, "Table"),
        });
        nav.RegisterNode(new NavNode { Key = Prefix + "reports", ParentKey = Prefix + "orders", Label = "Reports", Order = 2 });
        nav.RegisterNode(new NavNode
        {
            Key = Prefix + "daily", ParentKey = Prefix + "reports", Label = "Daily", Order = 0,
            Target = new ControllerRoute(Controller, "Daily"),
        });
        nav.RegisterNode(new NavNode
        {
            Key = Prefix + "weekly", ParentKey = Prefix + "reports", Label = "Weekly", Order = 1,
            Target = new ControllerRoute(Controller, "Weekly"),
        });

        // A second submenu, so two can be open or closed at once.
        nav.RegisterNode(new NavNode { Key = Prefix + "settings", Label = "Settings", IconKey = IconKeys.Nav.Settings, Order = 20 });
        nav.RegisterNode(new NavNode
        {
            Key = Prefix + "general", ParentKey = Prefix + "settings", Label = "General", Order = 0,
            Target = new ControllerRoute(Controller, "General"),
        });
        nav.RegisterNode(new NavNode { Key = Prefix + "messaging", ParentKey = Prefix + "settings", Label = "Messaging", Order = 1 });
        nav.RegisterNode(new NavNode
        {
            Key = Prefix + "email", ParentKey = Prefix + "messaging", Label = "Email", Order = 0,
            Target = new ControllerRoute(Controller, "Email"),
        });
        nav.RegisterNode(new NavNode
        {
            Key = Prefix + "sms", ParentKey = Prefix + "messaging", Label = "SMS", Order = 1,
            Target = new ControllerRoute(Controller, "Sms"),
        });

        // Theme picker and preview.
        nav.RegisterNode(new NavNode
        {
            Key = Prefix + "themes", Label = "Themes", IconKey = IconKeys.Nav.Configuration, Order = 30,
            Target = new ControllerRoute(Controller, "Themes"),
        });

        // External link and form link.
        nav.RegisterNode(new NavNode
        {
            Key = Prefix + "docs", Label = "Docs (external)", IconKey = IconKeys.Nav.Docs, Order = 90,
            Target = new ExternalLink(new Uri("https://openorder.cloud/")),
        });
        nav.RegisterNode(new NavNode
        {
            Key = Prefix + "signout", Label = "Sign out (test)", IconKey = IconKeys.Nav.Logout, Order = 100,
            Target = new FormLink("/dev/layouttest/signouttest",
                new Dictionary<string, string> { ["reason"] = "layout-test" }),
        });
    }
}
