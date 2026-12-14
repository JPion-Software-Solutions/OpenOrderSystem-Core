using OpenOrderSystem.Core.Services.Keyring;
using OpenOrderSystem.Core.Services.Keyring.Interfaces;

namespace OpenOrderSystem.Core.Tests.Services.Keyring;

/// <summary>The boot table: every combination of what is on disk and what the environment says.</summary>
public class KeyringBuilderTests : KeyringTestBase
{
    // ---- A: first run

    [Fact]
    public void FirstRun_WithoutMasterKey_CreatesPassThroughKeyring()
    {
        var (keyring, actions) = Build();

        Assert.Equal(KeyringBootActions.Created, actions);
        Assert.Equal(KeyProtection.None, keyring.GetStatus().Protection);
        Assert.True(File.Exists(KeyringPath));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(KeyringPath));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                File.GetUnixFileMode(Root));
        }
    }

    [Fact]
    public void FirstRun_WithMasterKey_GoesStraightToEnvironmentProtection()
    {
        var (keyring, actions) = Build(master: StrongKey);

        Assert.Equal(KeyringBootActions.Created | KeyringBootActions.MovedToEnvironment, actions);
        var status = keyring.GetStatus();
        Assert.Equal(KeyProtection.EnvironmentKek, status.Protection);
        Assert.Equal(1, status.DataKeyVersion);
        Assert.Matches("^[0-9a-f]{8}$", status.EnvironmentKeyFingerprint);
        Assert.Equal(KeyringWarnings.None, status.Warnings);
    }

    // ---- B: open as is

    [Fact]
    public void Reopen_PassThrough_KeepsSecretsAndWritesNothing()
    {
        Build().Keyring.SetSecret("smtp.password", "hunter2");
        var before = File.ReadAllBytes(KeyringPath);

        var (keyring, actions) = Build();

        Assert.Equal(KeyringBootActions.None, actions);
        Assert.Equal("hunter2", keyring.GetSecret("smtp.password"));
        Assert.Equal(before, File.ReadAllBytes(KeyringPath));
    }

    // ---- C: on-disk key + master key

    [Fact]
    public void DataKeyOnDisk_WithMasterKey_WrapsKeyAndRemovesUnwrappedCopy()
    {
        var first = Build().Keyring;
        first.SetSecret("a", "1");
        first.EnableEncryption();
        Assert.NotNull(ReadFile()["dataKeys"]![0]!["key"]);

        var (keyring, actions) = Build(master: StrongKey);

        Assert.Equal(KeyringBootActions.MovedToEnvironment, actions);
        Assert.Equal(KeyProtection.EnvironmentKek, keyring.GetStatus().Protection);
        Assert.Equal("1", keyring.GetSecret("a"));
        var dataKey = ReadFile()["dataKeys"]![0]!.AsObject();
        Assert.False(dataKey.ContainsKey("key"));
        Assert.True(dataKey.ContainsKey("wrapped"));
    }

    // ---- D: pass-through + master key

    [Fact]
    public void PassThrough_WithMasterKey_EncryptsEverythingAndWraps()
    {
        var first = Build().Keyring;
        first.SetSecret("a", "plain-value-a");
        first.SetSecret("b", "plain-value-b");

        var (keyring, actions) = Build(master: StrongKey);

        Assert.Equal(KeyringBootActions.EncryptionEnabled | KeyringBootActions.MovedToEnvironment, actions);
        Assert.Equal("plain-value-a", keyring.GetSecret("a"));
        Assert.Equal("plain-value-b", keyring.GetSecret("b"));
        Assert.DoesNotContain("plain-value", File.ReadAllText(KeyringPath));
    }

    // ---- E: environment, key matches

    [Fact]
    public void Environment_MatchingKey_OpensWithoutWriting()
    {
        Build(master: StrongKey).Keyring.SetSecret("a", "1");
        var before = File.ReadAllBytes(KeyringPath);

        var (keyring, actions) = Build(master: StrongKey);

        Assert.Equal(KeyringBootActions.None, actions);
        Assert.Equal("1", keyring.GetSecret("a"));
        Assert.Equal(before, File.ReadAllBytes(KeyringPath));
    }

    [Fact]
    public void Environment_MasterKeyWhitespaceIsIgnored()
    {
        Build(master: StrongKey).Keyring.SetSecret("a", "1");
        Assert.Equal("1", Build(master: StrongKey + "\n").Keyring.GetSecret("a"));
    }

    [Fact]
    public void Environment_OutdatedKdf_IsUpgraded()
    {
        Build(master: StrongKey, iterations: 1000).Keyring.SetSecret("a", "1");

        var (keyring, actions) = Build(master: StrongKey, iterations: 2000);

        Assert.Equal(KeyringBootActions.KdfUpgraded, actions);
        Assert.Equal(2000, (int)ReadFile()["kdf"]!["iterations"]!);
        Assert.Equal("1", keyring.GetSecret("a"));
        Assert.Equal(KeyringBootActions.None, Build(master: StrongKey, iterations: 2000).Actions);
        // A lower setting never downgrades.
        Assert.Equal(KeyringBootActions.None, Build(master: StrongKey, iterations: 1000).Actions);
    }

    // ---- F: environment, key missing

    [Fact]
    public void Environment_MissingMasterKey_Throws()
    {
        Build(master: StrongKey);
        var ex = Assert.Throws<KeyringUnavailableException>(() => Build());
        Assert.Equal(KeyringUnavailableReason.MasterKeyMissing, ex.Reason);
    }

    // ---- G: environment, key does not match

    [Fact]
    public void Environment_WrongMasterKey_WithoutPrevious_Throws()
    {
        Build(master: StrongKey);
        var ex = Assert.Throws<KeyringUnavailableException>(() => Build(master: OtherStrongKey));
        Assert.Equal(KeyringUnavailableReason.MasterKeyMismatch, ex.Reason);
        Assert.DoesNotContain(OtherStrongKey, ex.Message);
    }

    [Fact]
    public void Environment_WrongMasterKey_WrongPrevious_Throws()
    {
        Build(master: StrongKey);
        var ex = Assert.Throws<KeyringUnavailableException>(
            () => Build(master: OtherStrongKey, previous: "also-wrong"));
        Assert.Equal(KeyringUnavailableReason.PreviousKeyMismatch, ex.Reason);
    }

    [Fact]
    public void Environment_KeyReplacement_RewrapsWithNewKey()
    {
        Build(master: StrongKey).Keyring.SetSecret("a", "1");
        var oldFingerprint = Build(master: StrongKey).Keyring.GetStatus().EnvironmentKeyFingerprint;

        var (keyring, actions) = Build(master: OtherStrongKey, previous: StrongKey);

        Assert.Equal(KeyringBootActions.EnvironmentKeyReplaced, actions);
        Assert.Equal("1", keyring.GetSecret("a"));
        Assert.NotEqual(oldFingerprint, keyring.GetStatus().EnvironmentKeyFingerprint);
        Assert.True(keyring.MatchesEnvironmentKey(OtherStrongKey));

        // New key alone now works; the old one doesn't.
        Assert.Equal("1", Build(master: OtherStrongKey).Keyring.GetSecret("a"));
        Assert.Equal(KeyringUnavailableReason.MasterKeyMismatch,
            Assert.Throws<KeyringUnavailableException>(() => Build(master: StrongKey)).Reason);
    }

    [Fact]
    public void Environment_PreviousKeyLeftSet_IsReported()
    {
        Build(master: OtherStrongKey);
        Assert.Equal(KeyringBootActions.PreviousKeyStillSet, Build(master: OtherStrongKey, previous: StrongKey).Actions);
    }

    // ---- Release (leave environment protection)

    [Theory]
    [InlineData("true")]
    [InlineData("TRUE")]
    [InlineData("1")]
    public void Release_MovesDataKeyBackToDisk(string flag)
    {
        Build(master: StrongKey).Keyring.SetSecret("a", "1");

        var (keyring, actions) = Build(master: StrongKey, release: flag);

        Assert.Equal(KeyringBootActions.ReleasedToDisk, actions);
        var status = keyring.GetStatus();
        Assert.Equal(KeyProtection.DataKeyOnDisk, status.Protection);
        Assert.Equal(KeyringWarnings.DataKeyUnwrapped, status.Warnings);
        Assert.Null(status.EnvironmentKeyFingerprint);
        Assert.Equal("1", keyring.GetSecret("a"));
        Assert.False(ReadFile().ContainsKey("kdf"));

        // Leaving the flag set does not flip back; removing the master key now works.
        Assert.Equal(KeyringBootActions.None, Build(master: StrongKey, release: flag).Actions);
        Assert.Equal("1", Build().Keyring.GetSecret("a"));
    }

    [Fact]
    public void Release_WithoutMasterKey_Throws()
    {
        Build(master: StrongKey);
        Assert.Equal(KeyringUnavailableReason.MasterKeyMissing,
            Assert.Throws<KeyringUnavailableException>(() => Build(release: "true")).Reason);
    }

    [Fact]
    public void Release_DuringKeyReplacement_UsesPreviousKey()
    {
        Build(master: StrongKey).Keyring.SetSecret("a", "1");
        var (keyring, actions) = Build(master: OtherStrongKey, previous: StrongKey, release: "true");
        Assert.Equal(KeyringBootActions.EnvironmentKeyReplaced | KeyringBootActions.ReleasedToDisk, actions);
        Assert.Equal("1", keyring.GetSecret("a"));
    }

    [Fact]
    public void Release_OnPassThrough_DoesNothing()
    {
        Build();
        Assert.Equal(KeyringBootActions.None, Build(master: StrongKey, release: "true").Actions);
        Assert.Equal(KeyProtection.None, Build().Keyring.GetStatus().Protection);
    }

    // ---- Damaged files

    [Fact]
    public void InvalidJson_ThrowsCorruptAndLeavesFileAlone()
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(KeyringPath, "{ not json");
        Assert.Equal(KeyringUnavailableReason.Corrupt,
            Assert.Throws<KeyringUnavailableException>(() => Build()).Reason);
        Assert.Equal("{ not json", File.ReadAllText(KeyringPath));
    }

    [Fact]
    public void NewerFormat_ThrowsUnsupported()
    {
        Build();
        EditFile(f => f["format"] = 99);
        Assert.Equal(KeyringUnavailableReason.UnsupportedFormat,
            Assert.Throws<KeyringUnavailableException>(() => Build()).Reason);
    }

    [Fact]
    public void InconsistentFile_ThrowsCorrupt()
    {
        Build().Keyring.EnableEncryption();
        EditFile(f => f["currentDataKeyVersion"] = 7);
        Assert.Equal(KeyringUnavailableReason.Corrupt,
            Assert.Throws<KeyringUnavailableException>(() => Build()).Reason);
    }

    [Fact]
    public void TamperedWrappedKey_IsIndistinguishableFromWrongKey()
    {
        Build(master: StrongKey);
        EditFile(f =>
        {
            var wrapped = Convert.FromBase64String((string)f["dataKeys"]![0]!["wrapped"]!);
            wrapped[0] ^= 0xFF;
            f["dataKeys"]![0]!["wrapped"] = Convert.ToBase64String(wrapped);
        });
        Assert.Equal(KeyringUnavailableReason.MasterKeyMismatch,
            Assert.Throws<KeyringUnavailableException>(() => Build(master: StrongKey)).Reason);
    }
}
