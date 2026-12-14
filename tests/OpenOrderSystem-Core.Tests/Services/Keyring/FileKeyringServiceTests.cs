using Microsoft.Extensions.Logging.Abstractions;
using OpenOrderSystem.Core.Services.Keyring;
using OpenOrderSystem.Core.Services.Keyring.Interfaces;
using OpenOrderSystem.Core.Services.UI.Notification;
using OpenOrderSystem.Core.Services.UI.Notification.Interface;

namespace OpenOrderSystem.Core.Tests.Services.Keyring;

/// <summary>Runtime behavior of the keyring in each protection mode.</summary>
public class FileKeyringServiceTests : KeyringTestBase
{
    public static TheoryData<string> Modes => new() { "passthrough", "disk", "environment" };

    private FileKeyringService Open(string mode)
    {
        var keyring = mode == "environment" ? Build(master: StrongKey).Keyring : Build().Keyring;
        if (mode == "disk")
            keyring.EnableEncryption();
        return keyring;
    }

    private FileKeyringService Reopen(string mode) => mode == "environment" ? Build(master: StrongKey).Keyring : Build().Keyring;

    [Theory]
    [MemberData(nameof(Modes))]
    public void SetGetDelete_RoundTripsAndPersists(string mode)
    {
        var keyring = Open(mode);
        keyring.SetSecret("smtp.password", "p@ss wörd");
        keyring.SetSecret("db.password", "");
        Time.Advance(TimeSpan.FromMinutes(5));
        keyring.SetSecret("smtp.password", "replaced");

        var reopened = Reopen(mode);
        Assert.Equal("replaced", reopened.GetSecret("smtp.password"));
        Assert.Equal("", reopened.GetSecret("db.password"));
        Assert.True(reopened.HasSecret("db.password"));
        Assert.Equal(["db.password", "smtp.password"], reopened.GetSecretNames());

        var info = reopened.GetSecretInfo("smtp.password")!;
        Assert.Equal(Time.GetUtcNow(), info.UpdatedAt);
        Assert.Equal(mode == "passthrough" ? null : 1, info.DataKeyVersion);

        Assert.True(reopened.DeleteSecret("db.password"));
        Assert.False(reopened.DeleteSecret("db.password"));
        Assert.False(Reopen(mode).HasSecret("db.password"));
    }

    [Fact]
    public void MissingSecrets_BehaveAsDocumented()
    {
        var keyring = Open("disk");
        Assert.False(keyring.TryGetSecret("nope", out _));
        Assert.Null(keyring.GetSecretInfo("nope"));
        Assert.Equal("nope", Assert.Throws<MissingSecretException>(() => keyring.GetSecret("nope")).MissingKeys.Single());
    }

    [Fact]
    public void ExpandSecrets_ReplacesTokensAndReportsAllMissing()
    {
        IReadOnlyKeyringService keyring = Open("disk");
        ((IKeyringService)keyring).SetSecret("smtp.password", "s3cret");

        Assert.Equal("pw=s3cret;", keyring.ExpandSecrets("pw=<<key:smtp.password>>;"));
        var ex = Assert.Throws<MissingSecretException>(() => keyring.ExpandSecrets("<<key:a>><<key:b>><<key:a>>"));
        Assert.Equal(["a", "b"], ex.MissingKeys);
    }

    [Theory]
    [InlineData("")]
    [InlineData("smtp:password")]
    [InlineData("has space")]
    [InlineData("<<key:x>>")]
    public void SetSecret_RejectsInvalidNames(string key)
        => Assert.Throws<ArgumentException>(() => Open("passthrough").SetSecret(key, "v"));

    [Fact]
    public void SetSecret_RejectsOverlongNames()
        => Assert.Throws<ArgumentException>(() => Open("passthrough").SetSecret(new string('a', 201), "v"));

    [Fact]
    public void EncryptedModes_NeverWritePlainText()
    {
        Open("disk").SetSecret("a", "needle-value");
        Assert.DoesNotContain("needle-value", File.ReadAllText(KeyringPath));
    }

    [Fact]
    public void EnableEncryption_EncryptsExistingAndOnlyRunsOnce()
    {
        var keyring = Open("passthrough");
        keyring.SetSecret("a", "1");
        keyring.SetSecret("b", "2");
        var updated = keyring.GetSecretInfo("a")!.UpdatedAt;
        Time.Advance(TimeSpan.FromHours(1));

        Assert.Equal(2, keyring.EnableEncryption());

        var status = keyring.GetStatus();
        Assert.Equal(KeyProtection.DataKeyOnDisk, status.Protection);
        Assert.Equal(KeyringWarnings.DataKeyUnwrapped, status.Warnings);
        Assert.Equal(updated, keyring.GetSecretInfo("a")!.UpdatedAt);
        Assert.Equal("2", Reopen("disk").GetSecret("b"));
        Assert.Throws<InvalidOperationException>(() => keyring.EnableEncryption());
    }

    [Theory]
    [InlineData("disk")]
    [InlineData("environment")]
    public void RotateDataKey_ReencryptsEverything(string mode)
    {
        var keyring = Open(mode);
        keyring.SetSecret("a", "1");
        keyring.SetSecret("b", "2");
        var updated = keyring.GetSecretInfo("a")!.UpdatedAt;
        Time.Advance(TimeSpan.FromHours(1));

        Assert.Equal(2, keyring.RotateDataKey());

        Assert.Equal(2, keyring.GetStatus().DataKeyVersion);
        Assert.Equal(2, keyring.GetSecretInfo("a")!.DataKeyVersion);
        Assert.Equal(updated, keyring.GetSecretInfo("a")!.UpdatedAt);
        Assert.Single(ReadFile()["dataKeys"]!.AsArray()); // old key retired

        var reopened = Reopen(mode);
        Assert.Equal("1", reopened.GetSecret("a"));
        Assert.Equal("2", reopened.GetSecret("b"));
    }

    [Fact]
    public void RotateDataKey_InPassThrough_Throws()
        => Assert.Throws<InvalidOperationException>(() => Open("passthrough").RotateDataKey());

    [Fact]
    public void TamperedSecret_ThrowsDecryptionAndBlocksRotation()
    {
        var keyring = Open("disk");
        keyring.SetSecret("a", "1");
        keyring.SetSecret("b", "2");
        EditFile(f =>
        {
            var ct = Convert.FromBase64String((string)f["secrets"]![0]!["ciphertext"]!);
            ct[0] ^= 0xFF;
            f["secrets"]![0]!["ciphertext"] = Convert.ToBase64String(ct);
        });

        var reopened = Reopen("disk");
        Assert.Equal("a", Assert.Throws<KeyringDecryptionException>(() => reopened.GetSecret("a")).Key);
        Assert.Throws<KeyringDecryptionException>(() => reopened.TryGetSecret("a", out _));
        Assert.Equal("2", reopened.GetSecret("b"));

        var before = File.ReadAllBytes(KeyringPath);
        Assert.Throws<KeyringDecryptionException>(() => reopened.RotateDataKey());
        Assert.Equal(before, File.ReadAllBytes(KeyringPath));
        Assert.Equal(1, reopened.GetStatus().DataKeyVersion);
    }

    [Fact]
    public void CiphertextSwappedBetweenSecrets_FailsToDecrypt()
    {
        var keyring = Open("disk");
        keyring.SetSecret("a", "1");
        keyring.SetSecret("b", "2");
        EditFile(f =>
        {
            var a = f["secrets"]![0]!.AsObject();
            var b = f["secrets"]![1]!.AsObject();
            (a["nonce"], b["nonce"]) = (b["nonce"]!.DeepClone(), a["nonce"]!.DeepClone());
            (a["ciphertext"], b["ciphertext"]) = (b["ciphertext"]!.DeepClone(), a["ciphertext"]!.DeepClone());
        });

        Assert.Throws<KeyringDecryptionException>(() => Reopen("disk").GetSecret("a"));
    }

    [Fact]
    public void FailedWrite_ThrowsAndChangesNothing()
    {
        var keyring = Open("disk");
        keyring.SetSecret("a", "1");
        Directory.CreateDirectory(KeyringPath + ".tmp"); // temp file can't be replaced

        Assert.Throws<KeyringStorageException>(() => keyring.SetSecret("a", "2"));
        Assert.Equal("1", keyring.GetSecret("a"));
        Assert.Throws<KeyringStorageException>(() => keyring.RotateDataKey());
        Assert.Equal(1, keyring.GetStatus().DataKeyVersion);

        Directory.Delete(KeyringPath + ".tmp");
        Assert.Equal("1", Reopen("disk").GetSecret("a"));
    }

    [Fact]
    public void ConcurrentWrites_AllPersist()
    {
        var keyring = Open("disk");
        Parallel.For(0, 200, i => keyring.SetSecret($"s{i}", $"v{i}"));

        var reopened = Reopen("disk");
        Assert.Equal(200, reopened.GetSecretNames().Count);
        Assert.Equal("v123", reopened.GetSecret("s123"));
    }

    [Fact]
    public void MatchesEnvironmentKey_OnlyForTheBootKey()
    {
        var keyring = Open("environment");
        Assert.True(keyring.MatchesEnvironmentKey(StrongKey));
        Assert.True(keyring.MatchesEnvironmentKey("  " + StrongKey + "\n"));
        Assert.False(keyring.MatchesEnvironmentKey(OtherStrongKey));
        Assert.False(keyring.MatchesEnvironmentKey(""));
    }

    [Fact]
    public void MatchesEnvironmentKey_FalseOutsideEnvironmentProtection()
        => Assert.False(Open("disk").MatchesEnvironmentKey(StrongKey));

    [Theory]
    [InlineData("hunter2", true)]
    [InlineData("correct horse battery staple", true)]
    [InlineData(StrongKey, false)]                                           // 32 bytes hex
    [InlineData("q83vEjRWeJq83vEjRWeJq83vEjRWeJq83vEjRWeJq80=", false)]   // 32 bytes base64
    public void WeakEnvironmentKey_IsFlagged(string key, bool weak)
    {
        var status = Build(master: key).Keyring.GetStatus();
        Assert.Equal(weak, status.Warnings.HasFlag(KeyringWarnings.WeakEnvironmentKey));
    }

    [Fact]
    public void Status_PassThrough()
    {
        var status = Open("passthrough").GetStatus();
        Assert.Equal(new KeyringStatus(KeyProtection.None, null, null, KeyringWarnings.PassThrough), status);
    }

    [Fact]
    public async Task ConditionReporter_RaisesAndResolvesToMatchStatus()
    {
        await using var notifications = new JsonNotificationService(
            Path.Combine(Path.GetDirectoryName(Root)!, "notifications.json"),
            NullLogger<JsonNotificationService>.Instance, Time);
        var keyring = Open("passthrough");
        var reporter = new KeyringConditionReporter(keyring, notifications);

        Assert.Equal(KeyringWarnings.PassThrough, await reporter.ReportAsync());
        var open = (await notifications.GetNotificationsAsync(NotificationTarget.Admin)).Where(n => n.IsOpen).ToList();
        var passThrough = Assert.Single(open);
        Assert.Equal(KeyringConditionReporter.PassThroughKey, passThrough.SourceKey);
        Assert.Equal(NotificationSeverity.Critical, passThrough.Severity);

        await reporter.ReportAsync(); // repeat is a no-op
        Assert.Single((await notifications.GetNotificationsAsync(NotificationTarget.Admin)).Where(n => n.IsOpen));

        keyring.EnableEncryption();
        Assert.Equal(KeyringWarnings.DataKeyUnwrapped, await reporter.ReportAsync());
        open = (await notifications.GetNotificationsAsync(NotificationTarget.Admin)).Where(n => n.IsOpen).ToList();
        Assert.Equal(KeyringConditionReporter.DataKeyUnwrappedKey, Assert.Single(open).SourceKey);
    }
}
