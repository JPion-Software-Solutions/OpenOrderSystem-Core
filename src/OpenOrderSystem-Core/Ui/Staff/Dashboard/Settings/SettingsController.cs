// OpenOrderSystem.Core/Ui/Staff/Dashboard/Settings/SettingsController.cs

using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using OpenOrderSystem.Core.Permissions;
using OpenOrderSystem.Core.Services.Addresses;
using OpenOrderSystem.Core.Services.Addresses.Interfaces;
using OpenOrderSystem.Core.Services.Config;
using OpenOrderSystem.Core.Services.Config.Interfaces;
using OpenOrderSystem.Core.Services.Permissions.Authorization;
using OpenOrderSystem.Core.Ui.Staff.Dashboard.Settings.DTO;
using OpenOrderSystem.Core.Ui.Validation;

namespace OpenOrderSystem.Core.Ui.Staff.Dashboard.Settings;

/// <summary>
/// The dashboard's settings pages that fit on one page each. Each reads and writes site-wide keys in the configuration
/// store. The hours pages have their own controller (<see cref="Hours.HoursController"/>).
/// </summary>
[OosUiActiveMode("run_oos")]
public class SettingsController(
    IConfigurationStore config,
    IAddressFormatService addressFormats,
    ILogger<SettingsController> logger)
    : Controller
{
    /// <summary>TempData key for the message shown after a successful save.</summary>
    public const string SavedMessageKey = "SettingsSaved";

    /// <summary>The country a business address starts in before one is saved.</summary>
    public const string DefaultCountry = "US";

    /// <summary>
    /// The business settings form, filled from the saved values. A setting that's missing (as on an install whose
    /// initial setup didn't write it) or unreadable shows as blank, so the page can always be used to set it.
    /// </summary>
    [HttpGet]
    [RequiresPermission(GeneralPermissions.ManageBusinessSettings)]
    public async Task<IActionResult> Business()
    {
        var dto = new BusinessDto
        {
            BusinessName = await ReadAsync(SiteConfigKeys.BusinessName) ?? string.Empty,
            LocationName = await ReadAsync(SiteConfigKeys.LocationName),
            BusinessAddress = await ReadAsync<PostalAddress>(SiteConfigKeys.BusinessAddress),
            BusinessPhone = await ReadAsync(SiteConfigKeys.BusinessPhone) ?? string.Empty,
            LogoUrl = await ReadAsync(SiteConfigKeys.LogoUrl),
        };

        return View(dto);
    }

    /// <summary>Saves the business settings, then shows the form again with a confirmation.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequiresPermission(GeneralPermissions.ManageBusinessSettings)]
    public async Task<IActionResult> Business(BusinessDto dto)
    {
        var address = ModelState.ValidateAddress(addressFormats, dto.BusinessAddress, nameof(BusinessDto.BusinessAddress),
            CultureInfo.CurrentUICulture.Name);
        if (!ModelState.IsValid || address is null)
            return View(dto);

        var name = dto.BusinessName.Trim();
        var location = NullIfEmpty(dto.LocationName?.Trim());

        var options = new IConfigurationStore.SetConfigOptions(
            ActorId: User.FindFirstValue(ClaimTypes.NameIdentifier),
            Reason: "Business settings");

        // A locked key isn't written (the store logs it). Every other key is still saved, and the page says which
        // weren't, rather than failing the whole form over one.
        var locked = new List<string>();
        async Task Set(string key, object value, string field)
        {
            if (await config.SetConfigurationAsync(key, value, options) is null) locked.Add(field);
        }

        await Set(SiteConfigKeys.BusinessName, name, "Business name");
        await Set(SiteConfigKeys.LocationName, location ?? string.Empty, "Location name");
        await Set(SiteConfigKeys.StoreNameFull, location is null ? name : $"{name} {location}", "Full store name");
        await Set(SiteConfigKeys.BusinessAddress, address, "Address");
        await Set(SiteConfigKeys.BusinessPhone, dto.BusinessPhone.Trim(), "Phone");
        await Set(SiteConfigKeys.LogoUrl, dto.LogoUrl?.Trim() ?? string.Empty, "Logo");

        if (locked.Count > 0)
        {
            logger.LogWarning("Business settings: {Fields} are locked and weren't saved.", string.Join(", ", locked));
            ModelState.AddModelError(string.Empty,
                $"These settings are locked by the system administrator and weren't changed: {string.Join(", ", locked)}. " +
                "Everything else was saved.");
            return View(dto);
        }

        TempData[SavedMessageKey] = "Business settings saved.";
        return RedirectToAction(nameof(Business));
    }

    /// <summary>
    /// The ordering channels page. A placeholder for now: channels are fixed in code
    /// (<see cref="Services.Ordering.Channels.BuiltInOrderChannelCatalog"/>) until they get their own configuration.
    /// </summary>
    [HttpGet]
    [RequiresPermission(GeneralPermissions.ManageOrderChannels)]
    public IActionResult Channels() => View();

    /// <summary>The taxes and fees page. A placeholder for now: V2 has no tax or fee model yet.</summary>
    [HttpGet]
    [RequiresPermission(GeneralPermissions.ManageTaxesAndFees)]
    public IActionResult Taxes() => View();

    /// <summary>A text setting, or <c>null</c> when it's missing, blank or can't be read.</summary>
    private async Task<string?> ReadAsync(string key)
    {
        try
        {
            return NullIfEmpty(await config.GetConfigurationAsync(key));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Business settings: couldn't read {Key}. The field is shown blank.", key);
            return null;
        }
    }

    /// <summary>A setting stored as JSON, or <c>null</c> when it's missing or can't be read.</summary>
    private async Task<T?> ReadAsync<T>(string key) where T : class
    {
        try
        {
            return await config.GetConfigurationAsync<T>(key);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Business settings: couldn't read {Key}. The field is shown blank.", key);
            return null;
        }
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
