using System.Text.Json.Nodes;
using OpenOrderSystem.Core.Services.Keyring;
using OpenOrderSystem.Core.Services.Keyring.Interfaces;

namespace OpenOrderSystem.Core.Tests.Services.Keyring;

/// <summary>The inspector reads names without a master key, never returns values, and never writes.</summary>
public class KeyringInspectorTests : KeyringTestBase
{
    private KeyringInventory Inspect(string? master = null, string? previous = null, bool checkMasterKey = false)
    {
        var env = new Dictionary<string, string?>
        {
            [KeyringBuilder.MasterKeyVariable] = master,
            [KeyringBuilder.PreviousMasterKeyVariable] = previous
        };
        return KeyringInspector.Inspect(Root, new KeyringInspectOptions
        {
            GetEnvironmentVariable = name => env.GetValueOrDefault(name),
            CheckMasterKey = checkMasterKey
        });
    }

    private FileKeyringService CreateWithSecrets(string? master = null, bool encrypt = false)
    {
        var keyring = Build(master: master).Keyring;
        keyring.SetSecret("db.password", "hunter2");
        keyring.SetSecret("smtp.password", "correct-horse");
        keyring.SetSecret("square.token", "sq0-secret");
        if (encrypt && master is null)
            keyring.EnableEncryption();
        return keyring;
    }

    private static string[] Names(KeyringInventory inventory) => inventory.Secrets.Select(s => s.Key).ToArray();

    // ---- Missing / valid

    [Fact]
    public void Missing_ReportsMissingAndCreatesNothing()
    {
        var inventory = Inspect();

        Assert.Equal(KeyringFileCondition.Missing, inventory.Condition);
        Assert.Empty(inventory.Secrets);
        Assert.True(inventory.IsComplete);
        Assert.False(Directory.Exists(Root));
    }

    [Fact]
    public void PassThrough_ListsNamesButNeverValues()
    {
        CreateWithSecrets();

        var inventory = Inspect();

        Assert.Equal(KeyringFileCondition.Valid, inventory.Condition);
        Assert.Equal(KeyProtection.None, inventory.Protection);
        Assert.Equal(["db.password", "smtp.password", "square.token"], Names(inventory));
        Assert.All(inventory.Secrets, s => Assert.Null(s.DataKeyVersion));
        Assert.All(inventory.Secrets, s => Assert.Equal(Time.GetUtcNow(), s.UpdatedAt));
        var dump = inventory.ToString() + string.Join("", inventory.Secrets);
        Assert.DoesNotContain("hunter2", dump);
        Assert.DoesNotContain("correct-horse", dump);
    }

    [Fact]
    public void EnvironmentProtected_ListsNamesWithoutTheMasterKey()
    {
        CreateWithSecrets(master: StrongKey);

        var inventory = Inspect();

        Assert.Equal(KeyringFileCondition.Valid, inventory.Condition);
        Assert.Equal(KeyProtection.EnvironmentKek, inventory.Protection);
        Assert.Equal(1, inventory.CurrentDataKeyVersion);
        Assert.Equal([1], inventory.DataKeyVersions);
        Assert.Equal(["db.password", "smtp.password", "square.token"], Names(inventory));
        Assert.All(inventory.Secrets, s => Assert.Equal(1, s.DataKeyVersion));
        Assert.Equal(MasterKeyCheck.NotChecked, inventory.MasterKey);
    }

    [Fact]
    public void Inspect_NeverWritesTheFile()
    {
        CreateWithSecrets(master: StrongKey);
        var before = File.ReadAllBytes(KeyringPath);
        var stamp = File.GetLastWriteTimeUtc(KeyringPath);

        // Includes cases where Build would have rewritten the file (key replacement, KDF upgrade).
        Inspect(master: OtherStrongKey, previous: StrongKey, checkMasterKey: true);
        Inspect(checkMasterKey: true);

        Assert.Equal(before, File.ReadAllBytes(KeyringPath));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(KeyringPath));
        Assert.Equal([KeyringBuilder.KeyringFileName], Directory.GetFiles(Root).Select(Path.GetFileName));
    }

    // ---- Master key check

    [Fact]
    public void MasterKeyCheck_Unlocks()
    {
        CreateWithSecrets(master: StrongKey);
        Assert.Equal(MasterKeyCheck.Unlocks, Inspect(master: StrongKey, checkMasterKey: true).MasterKey);
    }

    [Fact]
    public void MasterKeyCheck_NotSet()
    {
        CreateWithSecrets(master: StrongKey);
        Assert.Equal(MasterKeyCheck.NotSet, Inspect(checkMasterKey: true).MasterKey);
    }

    [Fact]
    public void MasterKeyCheck_OnlyPreviousUnlocks()
    {
        CreateWithSecrets(master: StrongKey);
        Assert.Equal(MasterKeyCheck.OnlyPreviousUnlocks,
            Inspect(master: OtherStrongKey, previous: StrongKey, checkMasterKey: true).MasterKey);
    }

    [Fact]
    public void MasterKeyCheck_NeitherUnlocks()
    {
        CreateWithSecrets(master: StrongKey);
        Assert.Equal(MasterKeyCheck.NeitherUnlocks, Inspect(master: OtherStrongKey, checkMasterKey: true).MasterKey);
        Assert.Equal(MasterKeyCheck.NeitherUnlocks,
            Inspect(master: OtherStrongKey, previous: "also-wrong", checkMasterKey: true).MasterKey);
    }

    [Fact]
    public void MasterKeyCheck_NotApplicableOutsideEnvironmentProtection()
    {
        CreateWithSecrets(encrypt: true);
        Assert.Equal(MasterKeyCheck.NotApplicable, Inspect(master: StrongKey, checkMasterKey: true).MasterKey);
    }

    // ---- Damaged files

    [Fact]
    public void StructurallyCorrupt_StillListsEveryName()
    {
        CreateWithSecrets(master: StrongKey);
        EditFile(json => json["dataKeys"]![0]!["wrapped"] = "AAAA");

        var inventory = Inspect(master: StrongKey, checkMasterKey: true);

        Assert.Equal(KeyringFileCondition.Corrupt, inventory.Condition);
        Assert.False(inventory.IsComplete);
        Assert.Contains("data key version 1", inventory.Problem);
        Assert.Equal(KeyProtection.EnvironmentKek, inventory.Protection);
        Assert.Equal(1, inventory.Format);
        Assert.Equal(["db.password", "smtp.password", "square.token"], Names(inventory));
        Assert.All(inventory.Secrets, s => Assert.Equal(1, s.DataKeyVersion));
        Assert.Equal(MasterKeyCheck.NotApplicable, inventory.MasterKey);
    }

    [Fact]
    public void Truncated_ListsNamesBeforeTheCut()
    {
        CreateWithSecrets(master: StrongKey);
        var text = File.ReadAllText(KeyringPath);
        var cut = text.IndexOf("\"square.token\"", StringComparison.Ordinal);
        File.WriteAllText(KeyringPath, text[..cut]);

        var inventory = Inspect();

        Assert.Equal(KeyringFileCondition.Corrupt, inventory.Condition);
        Assert.Equal(["db.password", "smtp.password"], Names(inventory));
        Assert.Equal(1, inventory.SkippedEntries); // the cut-off entry, whose name was not reached
    }

    [Fact]
    public void Garbage_IsCorruptWithNoNames()
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(KeyringPath, "not json at all");

        var inventory = Inspect();

        Assert.Equal(KeyringFileCondition.Corrupt, inventory.Condition);
        Assert.Empty(inventory.Secrets);
        Assert.NotNull(inventory.Problem);
    }

    [Fact]
    public void NewerFormat_ListsNamesBestEffort()
    {
        CreateWithSecrets();
        EditFile(json => json["format"] = 99);

        var inventory = Inspect();

        Assert.Equal(KeyringFileCondition.UnsupportedFormat, inventory.Condition);
        Assert.Equal(99, inventory.Format);
        Assert.Equal(["db.password", "smtp.password", "square.token"], Names(inventory));
    }

    [Fact]
    public void Salvage_SkipsInvalidAndDuplicateNames_KeepingTheNewestDuplicate()
    {
        CreateWithSecrets();
        EditFile(json =>
        {
            var secrets = json["secrets"]!.AsArray();
            secrets.Add(new JsonObject { ["key"] = "bad name!", ["value"] = "x", ["updatedAt"] = "2026-11-03T12:00:00+00:00" });
            secrets.Add(new JsonObject { ["value"] = "no name" });
            secrets.Add(new JsonObject { ["key"] = "db.password", ["value"] = "x", ["updatedAt"] = "2030-01-01T00:00:00+00:00" });
        });

        var inventory = Inspect();

        Assert.Equal(KeyringFileCondition.Corrupt, inventory.Condition);
        Assert.Equal(["db.password", "smtp.password", "square.token"], Names(inventory));
        Assert.Equal(3, inventory.SkippedEntries);
        Assert.Equal(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero),
            inventory.Secrets.Single(s => s.Key == "db.password").UpdatedAt);
    }
}
