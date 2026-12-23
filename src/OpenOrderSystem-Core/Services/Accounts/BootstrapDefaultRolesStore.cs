using OpenOrderSystem.Core.Bootstrapper;
using OpenOrderSystem.Core.Services.Accounts.Interfaces;

namespace OpenOrderSystem.Core.Services.Accounts;

/// <summary>
/// The <see cref="IDefaultRolesStore"/> backed by the bootstrap config, under <see cref="ConfigKey"/>. Registered
/// as a singleton in <c>RunOOS</c>.
/// </summary>
/// <remarks>
/// The bootstrap config is a plain dictionary written to a file, and isn't safe to read while another thread
/// writes it. Reads and writes here take one lock; the only other writers run at startup, before requests.
/// </remarks>
public sealed class BootstrapDefaultRolesStore(Configuration bootConfig) : IDefaultRolesStore
{
    /// <summary>The bootstrap config key holding the default role ids (a string array).</summary>
    public const string ConfigKey = "USERS:DEFAULT_ROLE_IDS";

    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <inheritdoc />
    public IReadOnlyList<string>? Get()
    {
        _lock.Wait();
        try
        {
            return bootConfig.GetConfig<string[]>(ConfigKey);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    public async Task SetAsync(IReadOnlyList<string> roleIds)
    {
        ArgumentNullException.ThrowIfNull(roleIds);
        await _lock.WaitAsync();
        try
        {
            bootConfig.SetConfig(ConfigKey, roleIds.ToArray());
            await bootConfig.SaveChangesAsync();
        }
        finally
        {
            _lock.Release();
        }
    }
}
