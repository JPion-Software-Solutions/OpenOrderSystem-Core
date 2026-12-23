// OpenOrderSystem.Core/Ui/Staff/Dashboard/Users/AccountDtos.cs

using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using OpenOrderSystem.Core.Services.Accounts;

namespace OpenOrderSystem.Core.Ui.Staff.Dashboard.Users;

/// <summary>The add account dialog's form.</summary>
public sealed class NewAccountDto
{
    /// <summary>The longest user name or email address Identity stores.</summary>
    public const int MaxLength = 256;

    [Required(ErrorMessage = "Enter a user name.")]
    [StringLength(MaxLength, ErrorMessage = "Use 256 characters or fewer.")]
    public string UserName { get; set; } = string.Empty;

    [EmailAddress(ErrorMessage = "Enter a valid email address, or leave it blank.")]
    [StringLength(MaxLength, ErrorMessage = "Use 256 characters or fewer.")]
    public string? Email { get; set; }

    [Required(ErrorMessage = "Enter a password.")]
    public string Password { get; set; } = string.Empty;

    [Compare(nameof(Password), ErrorMessage = "The passwords don't match.")]
    public string? ConfirmPassword { get; set; }

    public List<string> Roles { get; set; } = [];

    /// <summary>
    /// Whether the form had role choices. Without them (the user can't give roles) the account gets the default
    /// roles.
    /// </summary>
    public bool RolesShown { get; set; }
}

/// <summary>An account's edit dialog's form.</summary>
public sealed class EditAccountDto
{
    [Required]
    public string Id { get; set; } = string.Empty;

    [EmailAddress(ErrorMessage = "Enter a valid email address, or leave it blank.")]
    [StringLength(NewAccountDto.MaxLength, ErrorMessage = "Use 256 characters or fewer.")]
    public string? Email { get; set; }

    /// <summary>Whether the form had the email field. Without it, the email address is left alone rather than cleared.</summary>
    public bool EmailShown { get; set; }

    public List<string> Roles { get; set; } = [];

    /// <summary>The account's direct grants: permissions given to it, not through a role.</summary>
    public List<string> Grants { get; set; } = [];

    /// <summary>
    /// Whether the form had role and permission choices. Without them (the user can't change this account's
    /// access), roles and permissions are left alone rather than cleared.
    /// </summary>
    public bool AccessShown { get; set; }

    /// <summary>The dialog's starting values for an account.</summary>
    public static EditAccountDto From(UserAccount account) => new()
    {
        Id = account.Id,
        Email = account.Email,
        Roles = account.Roles.ToList(),
        Grants = account.DirectGrants.ToList(),
    };
}

/// <summary>An account's reset password dialog's form.</summary>
public sealed class ResetPasswordDto
{
    [Required]
    public string Id { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter a new password.")]
    public string Password { get; set; } = string.Empty;

    [Compare(nameof(Password), ErrorMessage = "The passwords don't match.")]
    public string? ConfirmPassword { get; set; }
}

/// <summary>Text the accounts page shows for roles, statuses and the password rules.</summary>
public static class AccountText
{
    /// <summary>A role's name for people: "system_admin" reads "System admin", "manager" reads "Manager".</summary>
    public static string Role(string name) => RoleNames.Display(name);

    /// <summary>
    /// A grant for people: a permission's display name, "Everything in orders" for the wildcard <c>orders.*</c>, or
    /// the grant itself, marked, for a permission that no longer exists (retired, or its plugin removed).
    /// </summary>
    public static string Permission(string grant, IReadOnlyDictionary<string, string> names) =>
        names.GetValueOrDefault(grant)
        ?? (IsWildcard(grant) ? $"Everything in {grant[..^2].Replace('.', ' ')}" : $"{grant} (no longer exists)");

    /// <summary>
    /// Whether a grant is a permission that no longer exists. Those match nothing, and anyone who can edit the
    /// role or account can take them away.
    /// </summary>
    public static bool IsRetired(string grant, IReadOnlyDictionary<string, string> names) =>
        !names.ContainsKey(grant) && !IsWildcard(grant);

    private static bool IsWildcard(string grant) => grant.EndsWith(".*", StringComparison.Ordinal);

    /// <summary>The password rules as one sentence, such as "At least 8 characters, with a number and a symbol."</summary>
    public static string PasswordRules(PasswordOptions rules)
    {
        var needs = new List<string>();
        if (rules.RequireDigit) needs.Add("a number");
        if (rules.RequireLowercase) needs.Add("a lowercase letter");
        if (rules.RequireUppercase) needs.Add("an uppercase letter");
        if (rules.RequireNonAlphanumeric) needs.Add("a symbol");

        var text = $"At least {rules.RequiredLength} characters";
        if (needs.Count > 0)
            text += ", with " + (needs.Count == 1 ? needs[0] : string.Join(", ", needs[..^1]) + " and " + needs[^1]);
        return text + ".";
    }
}
