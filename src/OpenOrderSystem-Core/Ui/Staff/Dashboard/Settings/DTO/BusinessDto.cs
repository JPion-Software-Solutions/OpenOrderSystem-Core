// OpenOrderSystem.Core/Ui/Staff/Dashboard/Settings/DTO/BusinessDto.cs

using System.ComponentModel.DataAnnotations;
using OpenOrderSystem.Core.Services.Addresses;
using OpenOrderSystem.Core.Ui.Validation;

namespace OpenOrderSystem.Core.Ui.Staff.Dashboard.Settings.DTO;

/// <summary>The business settings form: who the business is and how customers reach it.</summary>
/// <remarks>
/// Data annotations can't check an address against its country's rules: call
/// <see cref="AddressModelStateExtensions.ValidateAddress"/> with the prefix <c>BusinessAddress</c> before saving, and
/// save the normalized address it returns.
/// </remarks>
public class BusinessDto
{
    /// <summary>Public name of the business.</summary>
    [Required]
    [StringLength(100)]
    public string BusinessName { get; set; } = string.Empty;

    /// <summary>Name of this location, when the business has more than one (<c>Downtown</c>).</summary>
    [StringLength(100)]
    public string? LocationName { get; set; }

    /// <summary>Physical address of the business.</summary>
    [Required]
    public PostalAddress? BusinessAddress { get; set; }

    /// <summary>Phone number customers can reach the business at, as it should be shown to them.</summary>
    [Required]
    [StringLength(32)]
    [PhoneNumber]
    [DataType(DataType.PhoneNumber)]
    public string BusinessPhone { get; set; } = string.Empty;

    /// <summary>
    /// The logo: a path to this site's media (<c>/media/...</c>) or a public <c>https://</c> URL. A public URL is for
    /// sharing one logo between OOS instances or with another website; whoever sets it is responsible for what that
    /// URL serves and accepts any responsibility therein.
    /// </summary>
    [StringLength(2048)]
    [HttpsOrSitePath]
    public string? LogoUrl { get; set; }
}
