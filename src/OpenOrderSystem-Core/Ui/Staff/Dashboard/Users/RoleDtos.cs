// OpenOrderSystem.Core/Ui/Staff/Dashboard/Users/RoleDtos.cs

using System.ComponentModel.DataAnnotations;
using OpenOrderSystem.Core.Services.Accounts;

namespace OpenOrderSystem.Core.Ui.Staff.Dashboard.Users;

/// <summary>The add role dialog's form.</summary>
public sealed class NewRoleDto
{
    [Required(ErrorMessage = "Give the role a name.")]
    [StringLength(RoleNames.MaxLength, ErrorMessage = "Use 64 characters or fewer.")]
    public string Name { get; set; } = string.Empty;

    public List<string> Grants { get; set; } = [];
}

/// <summary>A role's edit dialog's form.</summary>
public sealed class EditRoleDto
{
    [Required]
    public string Id { get; set; } = string.Empty;

    [Required(ErrorMessage = "Give the role a name.")]
    [StringLength(RoleNames.MaxLength, ErrorMessage = "Use 64 characters or fewer.")]
    public string Name { get; set; } = string.Empty;

    public List<string> Grants { get; set; } = [];

    /// <summary>The dialog's starting values for a role.</summary>
    public static EditRoleDto From(UserRole role) => new()
    {
        Id = role.Id,
        Name = RoleNames.Display(role.Name),
        Grants = role.Grants.ToList(),
    };
}

/// <summary>The default roles form.</summary>
public sealed class DefaultRolesDto
{
    /// <summary>The names of the roles new accounts get.</summary>
    public List<string> Roles { get; set; } = [];
}
