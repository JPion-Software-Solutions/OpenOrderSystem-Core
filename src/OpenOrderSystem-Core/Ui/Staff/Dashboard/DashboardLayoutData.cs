// OpenOrderSystem.Core/Ui/Staff/Dashboard/DashboardLayoutData.cs

using OpenOrderSystem.Core.Services.UI.Nav.Admin.Interface;

namespace OpenOrderSystem.Core.Ui.Staff.Dashboard;

/// <summary>
/// ViewData keys that <c>_DashboardLayout.cshtml</c> reads, for pages that need to change what it shows.
/// </summary>
public static class DashboardLayoutData
{
    /// <summary>
    /// An <see cref="IAdminNavService"/> whose menu the layout shows in place of the admin menu. For pages outside
    /// the admin, such as the layout test pages, that bring their own menu so it never mixes with the real one.
    /// </summary>
    public const string NavService = "DashboardLayout.NavService";
}
