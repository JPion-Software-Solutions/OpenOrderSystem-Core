// OpenOrderSystem.Core/Ui/Staff/Dashboard/Catalog/CatalogController.cs

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using OpenOrderSystem.Core.Permissions;
using OpenOrderSystem.Core.Services.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Batches;
using OpenOrderSystem.Core.Services.Catalog.Dto;
using OpenOrderSystem.Core.Services.Catalog.Interfaces;
using OpenOrderSystem.Core.Services.Catalog.Tags;
using OpenOrderSystem.Core.Services.Config.Interfaces;
using OpenOrderSystem.Core.Services.Permissions.Authorization;

namespace OpenOrderSystem.Core.Ui.Staff.Dashboard.Catalog;

/// <summary>
/// The dashboard's catalog pages: what the store sells.
/// Placeholders for now: each page says it isn't ready yet. Changes made on them are reviewed and saved together, in the
/// dialog in <c>_CatalogAdmin.cshtml</c>.
/// </summary>
[OosUiActiveMode("run_oos")]
public class CatalogController(
    ICatalogManager catalog,
    ICatalogBatchStore batches,
    ICatalogTagRegistry tags,
    ITimeNormalizationService time,
    ILogger<CatalogController> logger)
    : Controller
{
    /// <summary>TempData key for the message shown after changes are applied or scheduled.</summary>
    public const string SavedMessageKey = "CatalogSaved";

    /// <summary>The products page. A placeholder for now.</summary>
    [HttpGet]
    [RequiresPermission(CatalogPermissions.ManageCatalog)]
    public IActionResult Products() => View();

    /// <summary>The options page: choices customers make for a product. A placeholder for now.</summary>
    [HttpGet]
    [RequiresPermission(CatalogPermissions.ManageCatalog)]
    public IActionResult Options() => View();

    /// <summary>The categories page: the groups products are listed in. A placeholder for now.</summary>
    [HttpGet]
    [RequiresPermission(CatalogPermissions.ManageCatalog)]
    public IActionResult Categories() => View();

    /// <summary>The media page: pictures for products and categories. A placeholder for now.</summary>
    [HttpGet]
    [RequiresPermission(CatalogPermissions.ManageCatalog)]
    public IActionResult Media() => View();

    /// <summary>The promotions page: coupons and discounts. A placeholder for now.</summary>
    [HttpGet]
    [RequiresPermission(CatalogPermissions.ManagePromotions)]
    public IActionResult Promotions() => View();

    /// <summary>Describes pending changes for the review dialog, with whatever would stop them from being applied now.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequiresPermission(CatalogPermissions.ManageCatalog)]
    public async Task<IActionResult> PreviewBatch(string? batchJson)
    {
        if (!TryRead(batchJson, out var batch)) return Unreadable();

        var check = await catalog.CheckBatch(batch);
        if (check.Status == CatalogResultStatus.StorageError) return Refused(check);

        var zone = TimeZoneInfo.FindSystemTimeZoneById(await time.GetLocalTimezoneId());
        var describer = new CatalogBatchDescriber(batch, await catalog.GetBatchNames(batch), tags, zone, CultureInfo.CurrentCulture);
        return Json(new BatchPreviewDto(describer.Describe(), check.Problems));
    }

    /// <summary>
    /// Applies pending changes now, or schedules them. Refused changes come back with the reasons, and nothing is saved.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequiresPermission(CatalogPermissions.ManageCatalog)]
    public async Task<IActionResult> SubmitBatch(SubmitBatchDto dto)
    {
        if (!TryRead(dto.BatchJson, out var batch)) return Unreadable();
        // A date that can't be read must not turn into "no end".
        if (!ModelState.IsValid) return BadRequest(new BatchRefusedDto("Check the dates and try again.", []));

        if (!dto.Scheduled)
        {
            var applied = await catalog.ApplyBatch(batch);
            if (!applied.IsSuccess) return Refused(applied);
            TempData[SavedMessageKey] = "Changes applied.";
            return Json(new { });
        }

        if (dto.ApplyAt is null) return BadRequest(new BatchRefusedDto("Choose when to apply the changes.", []));
        var zone = TimeZoneInfo.FindSystemTimeZoneById(await time.GetLocalTimezoneId());
        if (ToStoreTime(dto.ApplyAt, zone) is not { } start || dto.RevertAt is not null && ToStoreTime(dto.RevertAt, zone) is null)
            return BadRequest(new BatchRefusedDto("The clocks skip that time when daylight saving time starts. Choose another.", []));
        if (start < DateTimeOffset.UtcNow)
            return BadRequest(new BatchRefusedDto("The time to apply the changes has already passed.", []));

        var result = await batches.ScheduleBatch(new CatalogBatchScheduleDto(dto.Name ?? string.Empty, batch, start,
            User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty, ToStoreTime(dto.RevertAt, zone)));
        if (!result.IsSuccess) return Refused(result);

        TempData[SavedMessageKey] = $"Changes scheduled for {start.ToString("g", CultureInfo.CurrentCulture)}." +
            (result.Warnings.Count > 0 ? " Some don't match the catalog right now. If they still don't by then, none will be applied." : string.Empty);
        return Json(new { });
    }

    private static bool TryRead(string? json, [NotNullWhen(true)] out CatalogBatch? batch) =>
        CatalogBatchJson.TryRead(json ?? string.Empty, out batch, out _);

    private BadRequestObjectResult Unreadable() => BadRequest(new BatchRefusedDto("These changes can't be read. Discard them and start again.", []));

    private ObjectResult Refused(CatalogBatchResult result)
    {
        if (result.Status == CatalogResultStatus.StorageError)
        {
            logger.LogError("Catalog changes couldn't be saved: {Message}", result.Message);
            return StatusCode(StatusCodes.Status500InternalServerError, new BatchRefusedDto("Something went wrong, and nothing was saved. Try again.", []));
        }
        // The service's own message is only for people when there is no list of problems.
        var message = result.Problems.Count > 0 ? "These changes can't be saved as they are, so nothing was changed." : result.Message;
        return Conflict(new BatchRefusedDto(message ?? "These changes can't be saved.", result.Problems));
    }

    /// <summary>A time on the store's clock, or null for one the clocks skip.</summary>
    private static DateTimeOffset? ToStoreTime(DateTime? local, TimeZoneInfo zone)
    {
        if (local is not { } value) return null;
        value = DateTime.SpecifyKind(value, DateTimeKind.Unspecified);
        return zone.IsInvalidTime(value) ? null : new DateTimeOffset(value, zone.GetUtcOffset(value));
    }
}
