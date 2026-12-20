// OpenOrderSystem.Core/API/V2/Dashboard/DashboardEndpoints.cs

using OpenOrderSystem.Core.Permissions;
using OpenOrderSystem.Core.Services.Permissions;
using OpenOrderSystem.Core.Services.UI.Dashboard.Interfaces;

namespace OpenOrderSystem.Core.API.V2.Dashboard;

/// <summary>
/// <c>GET /api/v2/dashboard/summary</c>: how the current business day is going, for the dashboard's main page
/// (js/dashboard/home.js polls it). Needs <see cref="GeneralPermissions.ViewDashboard"/>; sales figures are
/// included only for users who also hold <see cref="GeneralPermissions.ViewBusinessReports"/>, and are
/// <see langword="null"/> otherwise.
/// </summary>
public static class DashboardEndpoints
{
    /// <summary>Maps the dashboard routes.</summary>
    public static WebApplication MapDashboardEndpoints(this WebApplication app)
    {
        app.MapGet("/api/v2/dashboard/summary", GetSummary)
            .RequireAuthorization(GeneralPermissions.ViewDashboard);
        return app;
    }

    private static async Task<IResult> GetSummary(IDashboardSummaryService dashboard, CurrentUserPermissions permissions)
    {
        var includeBusiness = await permissions.HasAsync(GeneralPermissions.ViewBusinessReports);
        return Results.Json(await dashboard.GetSummaryAsync(includeBusiness));
    }
}
