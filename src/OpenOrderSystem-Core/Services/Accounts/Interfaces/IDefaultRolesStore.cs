namespace OpenOrderSystem.Core.Services.Accounts.Interfaces;

/// <summary>
/// Where the default roles for new accounts are kept: the ids of the roles, so renaming a role keeps it a default.
/// Only <see cref="IUserAccountService"/> reads and writes it; it checks who may change them.
/// </summary>
/// <remarks>
/// Kept in the bootstrap config (<see cref="Accounts.BootstrapDefaultRolesStore"/>), not the config store: the
/// config store is readable from outside, and this is internal.
/// </remarks>
public interface IDefaultRolesStore
{
    /// <summary>The stored role ids, or <c>null</c> when they have never been set.</summary>
    IReadOnlyList<string>? Get();

    /// <summary>Stores the role ids, replacing any before.</summary>
    Task SetAsync(IReadOnlyList<string> roleIds);
}
