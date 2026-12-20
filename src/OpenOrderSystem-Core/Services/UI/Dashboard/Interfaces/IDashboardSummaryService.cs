// OpenOrderSystem.Core/Services/UI/Dashboard/Interfaces/IDashboardSummaryService.cs

namespace OpenOrderSystem.Core.Services.UI.Dashboard.Interfaces;

/// <summary>
/// Scoped, read-only service that gathers what the dashboard's main page shows. It only assembles: the figures
/// come from the order query, timekeeping and reporting services.
/// </summary>
public interface IDashboardSummaryService
{
    /// <summary>Builds the summary for the current business day.</summary>
    /// <param name="includeBusiness">
    /// Whether to include sales figures. Pass <see langword="false"/> for users without the business reports
    /// permission; the figures are then never worked out.
    /// </param>
    Task<DashboardSummary> GetSummaryAsync(bool includeBusiness);
}
