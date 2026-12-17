using OpenOrderSystem.Core.Services.UI.Nav;
using OpenOrderSystem.Core.Services.UI.Nav.Admin;

namespace OpenOrderSystem.Core.Tests.Services.UI.Nav;

/// <summary>The admin menu is at most three levels: top level, submenu, context popover.</summary>
public sealed class AdminNavServiceDepthTests
{
    private static readonly NavTarget Link = new PageRoute("/Index");

    private static AdminNavService WithTwoSubmenuLevels()
    {
        var nav = new AdminNavService();
        nav.RegisterNode(new NavNode { Key = "top" });
        nav.RegisterNode(new NavNode { Key = "sub", ParentKey = "top" });
        return nav;
    }

    [Fact]
    public void Link_at_depth_three_is_accepted()
    {
        var nav = WithTwoSubmenuLevels();

        nav.RegisterNode(new NavNode { Key = "leaf", ParentKey = "sub", Target = Link });

        Assert.Equal(3, nav.NavNodes.Count);
    }

    [Fact]
    public void Submenu_at_depth_three_is_rejected()
    {
        var nav = WithTwoSubmenuLevels();

        var ex = Assert.Throws<InvalidOperationException>(
            () => nav.RegisterNode(new NavNode { Key = "deep-sub", ParentKey = "sub" }));

        Assert.Contains("depth 3", ex.Message);
        Assert.Equal(2, nav.NavNodes.Count);
    }

    [Fact]
    public void Submenus_at_depths_one_and_two_are_accepted()
    {
        var nav = WithTwoSubmenuLevels();

        Assert.Equal(2, nav.NavNodes.Count);
    }

    [Fact]
    public void Max_depth_is_three()
    {
        Assert.Equal(3, AdminNavService.MaxDepth);
    }
}
