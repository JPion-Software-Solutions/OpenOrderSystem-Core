using Microsoft.EntityFrameworkCore;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Devices.V1.Printer;

namespace OpenOrderSystem.Core.Services.Devices;

/// <summary>
/// Reads the printers registered in the device registry, for pickers such as a terminal's default printer. Scoped.
/// </summary>
/// <remarks>
/// Read-only and deliberately small: managing printers belongs to the device services. If those grow a general
/// device query, this can move there.
/// </remarks>
public class PrinterDirectory(IDbContextFactory<OosDbContext> contextFactory)
{
    /// <summary>Every registered printer, by name.</summary>
    public async Task<IReadOnlyList<PrinterSummary>> ListAsync()
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        return await db.Devices
            .AsNoTracking()
            .Where(d => d.DeviceType == PrinterDeviceType.Key)
            .OrderBy(d => d.Name)
            .Select(d => new PrinterSummary(d.Id, d.Key, d.Name))
            .ToListAsync();
    }

    /// <summary>Whether <paramref name="id"/> is a registered printer.</summary>
    public async Task<bool> ExistsAsync(Guid id)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        return await db.Devices.AnyAsync(d => d.Id == id && d.DeviceType == PrinterDeviceType.Key);
    }
}

/// <summary>A registered printer.</summary>
/// <param name="Id">The device's ID, as stored in a terminal's <c>DefaultPrinterId</c>.</param>
/// <param name="Key">The device's unique key, such as <c>printer-kitchen-1</c>.</param>
/// <param name="Name">The display name, such as "Kitchen Printer".</param>
public sealed record PrinterSummary(Guid Id, string Key, string Name);
