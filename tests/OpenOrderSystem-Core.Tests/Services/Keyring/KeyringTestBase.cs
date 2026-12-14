using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using OpenOrderSystem.Core.Services.Keyring;

namespace OpenOrderSystem.Core.Tests.Services.Keyring;

public abstract class KeyringTestBase : IDisposable
{
    /// <summary>A generated-looking key (64 hex chars), so it is not flagged as weak.</summary>
    protected const string StrongKey = "9f2c4e6a8b0d1f3e5a7c9e1b3d5f7a9c2e4b6d8f0a1c3e5b7d9f1a3c5e7b9d0f";
    protected const string OtherStrongKey = "0a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f9";

    protected readonly string Root = Path.Combine(
        Directory.CreateTempSubdirectory("oos-keyring-tests").FullName, "protected");
    protected readonly FakeTimeProvider Time = new(new DateTimeOffset(2026, 11, 3, 12, 0, 0, TimeSpan.Zero));
    protected string KeyringPath => Path.Combine(Root, KeyringBuilder.KeyringFileName);

    public void Dispose()
    {
        try { Directory.Delete(Path.GetDirectoryName(Root)!, true); } catch { /* best effort */ }
    }

    /// <summary>Builds with the given environment variables and cheap KDF settings.</summary>
    protected KeyringBuildResult Build(
        string? master = null, string? previous = null, string? release = null, int iterations = 1000)
    {
        var env = new Dictionary<string, string?>
        {
            [KeyringBuilder.MasterKeyVariable] = master,
            [KeyringBuilder.PreviousMasterKeyVariable] = previous,
            [KeyringBuilder.ReleaseVariable] = release
        };
        return KeyringBuilder.Build(Root, new KeyringBuildOptions
        {
            GetEnvironmentVariable = name => env.GetValueOrDefault(name),
            KdfIterations = iterations,
            TimeProvider = Time
        });
    }

    protected JsonObject ReadFile() => JsonNode.Parse(File.ReadAllText(KeyringPath))!.AsObject();

    protected void EditFile(Action<JsonObject> edit)
    {
        var json = ReadFile();
        edit(json);
        File.WriteAllText(KeyringPath, json.ToJsonString());
    }
}
