using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using OpenOrderSystem.Core.Data;

namespace OpenOrderSystem.Core.Tests.Data;

/// <summary>
/// The legacy <see cref="ApplicationDbContext"/> has no design-time factory, so <c>dotnet ef</c> can't check it for
/// pending model changes. Its model is shared with V2 in places (MaintenanceBypassToken) and must keep matching
/// its snapshot, or the legacy database would need a migration. Delete this with the legacy context.
/// </summary>
public sealed class LegacyModelSnapshotTests
{
    [Fact]
    public void The_legacy_model_matches_its_snapshot()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=unused;Database=unused")
            .Options;
        using var context = new ApplicationDbContext(options);

        var snapshot = context.GetService<IMigrationsAssembly>().ModelSnapshot!.Model;
        if (snapshot is IMutableModel mutable) snapshot = mutable.FinalizeModel();
        snapshot = context.GetService<IModelRuntimeInitializer>().Initialize(snapshot);

        var differences = context.GetService<IMigrationsModelDiffer>().GetDifferences(
            snapshot.GetRelationalModel(),
            context.GetService<IDesignTimeModel>().Model.GetRelationalModel());

        Assert.True(differences.Count == 0,
            "ApplicationDbContext no longer matches its snapshot: " + string.Join(", ", differences.Select(d =>
                d is ITableMigrationOperation t ? $"{d.GetType().Name} on {t.Table}" : d.GetType().Name)));
    }
}
