using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OpenOrderSystem.Core.Services.Config.Interfaces;

namespace OpenOrderSystem.Core.Services.UI.Terminal;

/// <summary>
/// Saves unenrolled terminal configs. Every unenrolled config lives in one config store key, <see cref="ConfigKey"/>; the
/// browser keeps a random token in a cookie that picks its entry out. Scoped.
/// </summary>
/// <remarks>
/// <para>
/// <b>Tokens are never stored.</b> Entries are keyed by the SHA-256 of the token, so whoever can read
/// <see cref="ConfigKey"/> sees layouts and colors but can't take over a terminal. Tokens are 128 random bits as
/// 32 lowercase hex digits. Only the terminal's own actions, behind a permission, change the key.
/// </para>
/// <para>
/// Every change is a read-modify-write of that one key, so changes are serialized by a process-wide lock; reads
/// don't take it. This assumes one server process, as OOS runs today.
/// </para>
/// <para>
/// Entries are read one at a time. One that no longer reads back as a <see cref="UnenrolledTerminalConfigEntry"/> (for
/// example, after an enum member is renamed) acts as missing for its terminal but is kept as stored, so it can't
/// take the other terminals' configs with it; pruning still removes it on age.
/// </para>
/// <para>
/// Each entry carries the UTC day it was last read. Reading moves it forward, writing at most once a day, and
/// <see cref="PruneAsync"/> deletes entries not read for <see cref="RetentionDays"/> days.
/// </para>
/// </remarks>
public class UnenrolledTerminalConfigStore(
    IConfigurationStore config,
    ILogger<UnenrolledTerminalConfigStore> logger,
    TimeProvider? timeProvider = null)
{
    /// <summary>The config store key holding every unenrolled terminal config.</summary>
    public const string ConfigKey = "terminal:unenrolled_configs";

    /// <summary>Days a config is kept after it was last read. The unenrolled cookie lasts as long.</summary>
    public const int RetentionDays = 90;

    // The config store's own serializer settings, so stored entries read the same either way.
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly SemaphoreSlim WriteLock = new(1, 1);

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    /// <summary>Saves a new config and returns its token, for the unenrolled cookie.</summary>
    /// <remarks>The config isn't checked here; validate it first with <see cref="TerminalConfigValidator"/>.</remarks>
    public async Task<string> CreateAsync(TerminalConfig terminalConfig)
    {
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var entry = new UnenrolledTerminalConfigEntry(terminalConfig, Today(), _time.GetUtcNow());
        await ChangeAsync(entries =>
        {
            entries[Hash(token)] = ToJson(entry);
            return true;
        });
        return token;
    }

    /// <summary>
    /// The config for <paramref name="token"/>, or <see langword="null"/> if the token is malformed, unknown,
    /// pruned or unreadable. Moves its last-seen day to today if it's earlier.
    /// </summary>
    public async Task<TerminalConfig?> GetAsync(string? token)
    {
        if (!IsWellFormed(token))
            return null;

        var hash = Hash(token!);
        if (!(await ReadAsync()).TryGetValue(hash, out var json) || ParseEntry(json) is not { } entry)
            return null;

        if (entry.LastSeen < Today())
        {
            try
            {
                await ChangeAsync(entries =>
                {
                    if (!entries.TryGetValue(hash, out var current) || ParseEntry(current) is not { } fresh)
                        return false;
                    entries[hash] = ToJson(fresh with { LastSeen = Today() });
                    return true;
                });
            }
            catch (Exception ex)
            {
                // Only the last-seen day is lost; the next read tries again.
                logger.LogWarning(ex, "Couldn't update the last-seen day of a unenrolled terminal config.");
            }
        }

        return entry.Config;
    }

    /// <summary>Replaces the config for <paramref name="token"/>.</summary>
    /// <returns>False if there is no config for that token.</returns>
    /// <remarks>The config isn't checked here; validate it first with <see cref="TerminalConfigValidator"/>.</remarks>
    public async Task<bool> UpdateAsync(string? token, TerminalConfig terminalConfig)
    {
        if (!IsWellFormed(token))
            return false;

        var hash = Hash(token!);
        var found = false;
        await ChangeAsync(entries =>
        {
            if (!entries.TryGetValue(hash, out var current))
                return false;

            // An unreadable entry is replaced whole; its creation time is lost with it.
            var createdAt = ParseEntry(current)?.CreatedAt ?? _time.GetUtcNow();
            entries[hash] = ToJson(new UnenrolledTerminalConfigEntry(terminalConfig, Today(), createdAt));
            found = true;
            return true;
        });
        return found;
    }

    /// <summary>Deletes the config for <paramref name="token"/>, if there is one.</summary>
    public async Task DeleteAsync(string? token)
    {
        if (IsWellFormed(token))
            await ChangeAsync(entries => entries.Remove(Hash(token!)));
    }

    /// <summary>
    /// Deletes every unenrolled config not read in the last <see cref="RetentionDays"/> days, including unreadable
    /// ones, judged by their stored last-seen day. An entry without even that is deleted.
    /// </summary>
    /// <returns>How many were deleted.</returns>
    public async Task<int> PruneAsync()
    {
        var cutoff = Today().AddDays(-RetentionDays);
        var deleted = 0;
        await ChangeAsync(entries =>
        {
            foreach (var (hash, json) in entries.ToList())
            {
                if (LastSeenOf(json) is { } lastSeen && lastSeen >= cutoff)
                    continue;
                entries.Remove(hash);
                deleted++;
            }
            return deleted > 0;
        });

        if (deleted > 0)
            logger.LogInformation("Pruned {Count} unenrolled terminal configs not used since {Cutoff}.", deleted, cutoff);

        return deleted;
    }

    /// <summary>Whether <paramref name="token"/> has the shape of a token this store hands out.</summary>
    public static bool IsWellFormed(string? token) =>
        token is { Length: 32 } && token.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(token)));

    private DateOnly Today() => DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime);

    private static JsonElement ToJson(UnenrolledTerminalConfigEntry entry) => JsonSerializer.SerializeToElement(entry, JsonOptions);

    private static UnenrolledTerminalConfigEntry? ParseEntry(JsonElement json)
    {
        try
        {
            var entry = json.Deserialize<UnenrolledTerminalConfigEntry>(JsonOptions);
            return entry?.Config is null ? null : entry;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The entry's last-seen day, read on its own so an entry whose config no longer parses still has one.</summary>
    private static DateOnly? LastSeenOf(JsonElement json) =>
        json.ValueKind == JsonValueKind.Object &&
        json.TryGetProperty("lastSeen", out var value) &&
        value.ValueKind == JsonValueKind.String &&
        DateOnly.TryParse(value.GetString(), System.Globalization.CultureInfo.InvariantCulture, out var day)
            ? day
            : null;

    /// <summary>
    /// Every stored entry, still as JSON, by token hash. Empty if the key isn't set. Throws if the key holds
    /// something that isn't a JSON object, so a write never replaces a value it couldn't read.
    /// </summary>
    private async Task<Dictionary<string, JsonElement>> ReadAsync()
    {
        var raw = await config.GetConfigurationAsync(ConfigKey);
        if (string.IsNullOrWhiteSpace(raw))
            return [];

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(raw, JsonOptions) ?? [];
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Config key {ConfigKey} doesn't hold unenrolled terminal configs.", ex);
        }
    }

    /// <summary>
    /// Reads every entry, applies <paramref name="change"/> and, if it reports a change, saves, all under the write
    /// lock.
    /// </summary>
    private async Task ChangeAsync(Func<Dictionary<string, JsonElement>, bool> change)
    {
        await WriteLock.WaitAsync();
        try
        {
            var entries = await ReadAsync();
            if (!change(entries))
                return;

            if (await config.SetConfigurationAsync(ConfigKey, entries) is null)
                throw new InvalidOperationException($"Config key {ConfigKey} is locked, so unenrolled terminal configs can't be saved.");
        }
        finally
        {
            WriteLock.Release();
        }
    }
}

/// <summary>What is stored for one unenrolled terminal.</summary>
/// <param name="Config">The terminal's config.</param>
/// <param name="LastSeen">The UTC day the config was last read.</param>
/// <param name="CreatedAt">When the terminal was set up.</param>
public sealed record UnenrolledTerminalConfigEntry(TerminalConfig Config, DateOnly LastSeen, DateTimeOffset CreatedAt);
