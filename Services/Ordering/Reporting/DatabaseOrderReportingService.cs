using Microsoft.EntityFrameworkCore;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;
using OpenOrderSystem.Core.Services.Config.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.OrderNumbers;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Dto;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;
using OpenOrderSystem.Core.Services.Ordering.Timekeeping.Scheduling;

namespace OpenOrderSystem.Core.Services.Ordering.Reporting;

/// <summary>
/// Database implementation of <see cref="IOrderReportingService"/>.
/// </summary>
/// <remarks>
/// The period's orders are found by order number range, which is indexed, and loaded once. Line items, the
/// local time zone and the site schedule are only read when a requested section needs them. Each section then works out its data in
/// memory from the shared <see cref="OrderReportContext"/>.
/// </remarks>
public class DatabaseOrderReportingService : IOrderReportingService
{
    private readonly IDbContextFactory<OosDbContext> _contextFactory;
    private readonly IConfigurationStore _config;
    private readonly ITimeNormalizationService _time;
    private readonly IOrderReportSectionCatalog _sections;

    /// <summary>
    /// Initializes a new instance of <see cref="DatabaseOrderReportingService"/>.
    /// </summary>
    public DatabaseOrderReportingService(
        IDbContextFactory<OosDbContext> contextFactory,
        IConfigurationStore config,
        ITimeNormalizationService time,
        IOrderReportSectionCatalog sections)
    {
        _contextFactory = contextFactory;
        _config = config;
        _time = time;
        _sections = sections;
    }

    /// <inheritdoc/>
    public async Task<DateOnly> GetCurrentBusinessDayAsync()
    {
        var settings = await OrderingSettings.LoadAsync(_config, _time);
        return settings.BusinessDayOf(DateTimeOffset.UtcNow);
    }

    /// <inheritdoc/>
    public async Task<OrderReport> GetOrderReportAsync(OrderReportBob bob)
    {
        ArgumentNullException.ThrowIfNull(bob);
        var period = bob.Period;
        if (period.LastDay < period.FirstDay)
            throw new ArgumentException("The period's last day is before its first day.", nameof(bob));

        var sections = SectionsFor(bob);
        var data = new Dictionary<string, object>(StringComparer.Ordinal);
        if (sections.Count > 0)
        {
            // Read only when there's something to build, so a report with no sections never touches the database.
            var numbering = await OrderNumbering.LoadAsync(_config);
            var first = numbering.RangeFor(period.FirstDay).First;
            var last = numbering.RangeFor(period.LastDay).Last;

            var needs = sections.Aggregate(OrderReportNeeds.None, (n, s) => n | s.Needs);
            var context = await LoadAsync(period, numbering, first, last, needs);

            foreach (var section in sections)
            {
                data[section.Key] = section.Build(context)
                    ?? throw new InvalidOperationException($"Report section \"{section.Key}\" ({section.GetType().FullName}) returned null.");
            }
        }

        return new OrderReport(period, DateTimeOffset.UtcNow, data);
    }

    /// <summary>
    /// The builder's explicit sections, plus every catalog section without an explicit one when it asks for all.
    /// </summary>
    private List<IOrderReportSection> SectionsFor(OrderReportBob bob)
    {
        var sections = bob.Sections.ToList();
        if (bob.IncludesAllSections)
        {
            var explicitKeys = sections.Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
            sections.AddRange(_sections.Sections.Where(s => !explicitKeys.Contains(s.Key)));
        }

        return sections;
    }

    /// <summary>Loads the period's orders and queue state, plus whatever else <paramref name="needs"/> asks for.</summary>
    private async Task<OrderReportContext> LoadAsync(ReportPeriod period, OrderNumbering numbering, int first, int last, OrderReportNeeds needs)
    {
        List<OrderHeader> orders;
        HashSet<Guid> queued;
        await using (var db = await _contextFactory.CreateDbContextAsync())
        {
            var query = db.Orders.AsNoTracking()
                .Where(o => o.OrderNumber >= first && o.OrderNumber <= last);
            if (needs.HasFlag(OrderReportNeeds.LineItems))
                query = query.Include(o => o.LineItems);
            orders = await query.ToListAsync();

            // Joined on the order number range rather than an id list, which would grow with the period.
            queued = (await db.OrderQueue.AsNoTracking()
                    .Where(q => q.OrderHeader!.OrderNumber >= first && q.OrderHeader.OrderNumber <= last)
                    .Select(q => q.OrderHeaderId)
                    .ToListAsync())
                .ToHashSet();
        }

        var timeZone = needs.HasFlag(OrderReportNeeds.LocalTimeZone)
            ? TimeZoneInfo.FindSystemTimeZoneById(await _time.GetLocalTimezoneId())
            : null;

        Schedule? siteSchedule = null;
        TimeOnly endOfDay = default;
        if (needs.HasFlag(OrderReportNeeds.Schedule))
        {
            siteSchedule = (await _config.GetConfigurationAsync<ScheduleSet>(OrderingConfigKeys.Schedules))?.Resolve(null);
            endOfDay = await _config.GetConfigurationAsync(OrderingConfigKeys.EndOfDay, OrderingConfigKeys.DefaultEndOfDay);
        }

        return new OrderReportContext(period, numbering, orders, queued, needs, timeZone, siteSchedule, endOfDay);
    }
}
