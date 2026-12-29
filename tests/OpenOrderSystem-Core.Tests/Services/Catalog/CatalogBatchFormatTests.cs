using System.Collections;
using System.Text.Json;
using OpenOrderSystem.Core.Services.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Batches;

namespace OpenOrderSystem.Core.Tests.Services.Catalog;

/// <summary>Holds version 1 of the batch format still, since stored batches and batch-v1.js both rely on it.</summary>
public sealed class CatalogBatchFormatTests
{
    private const string Version1 = """
        batch: add, created, remove, update, version
        entry: id, key, metadata, optionId, options, productId, relations, status, summary, tags, type, values, variants
        change: new, previous
        relations: GroupKey, OptionKey, ParentKey, ProductKey
        statuses: Hidden, InternalOnly, OutOfStock
        product: AlbumId Id, CoverMediaId Id, Description Text, GroupId Id, IsArchived Archived, Keywords Text, Name Text
        variant: Barcode Barcode, Cost Money, GroupId Id, IsArchived Archived, Name Text, Price Money, Sku Text, StrikePrice Money
        option: GroupId Id, IsArchived Archived, Name Text, PriceDelta Money
        productOption: DefaultState DefaultState, PriceDeltaOverride Money
        category: Description Text, IsArchived Archived, Name Text, ParentId Id, SortPriority Integer
        optionGroup: Description Text, MaxSelections Integer, Name Text, SortPriority Integer
        """;

    [Fact]
    public void Version_1_has_not_changed()
    {
        Assert.Equal(1, CatalogBatch.CurrentVersion);
        var actual = string.Join('\n', Describe());
        Assert.True(Version1.ReplaceLineEndings("\n") == actual,
            $"""
            The catalog batch format changed. If something was only added, update Version1 here, and
            Ui/static/js/dashboard/catalog/batch-v1.js if it has a copy. If anything was renamed, removed or changed
            meaning, it needs a new version, and the server has to keep reading version 1. See
            docs/Services/Catalog/Catalog-Batches.md.

            It is now:
            {actual}
            """);
    }

    [Fact]
    public void The_script_knows_every_entry_type_and_relation()
    {
        var script = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "static/js/dashboard/catalog/batch-v1.js"));
        foreach (var type in Enum.GetNames<CatalogBatchEntryType>())
            Assert.Contains($"    {type}: '{Camel(type)}',", script);
        foreach (var relation in Relations())
            Assert.Contains($"    {relation}: '{relation}',", script);
    }

    private static IEnumerable<string> Describe()
    {
        yield return Line("batch", Properties(typeof(CatalogBatch)));
        yield return Line("entry", Properties(typeof(CatalogBatchEntry)));
        yield return Line("change", Properties(typeof(CatalogBatchChange)));
        yield return Line("relations", Relations());
        yield return Line("statuses", Enum.GetNames<CatalogStatus>());
        foreach (var type in Enum.GetValues<CatalogBatchEntryType>())
            yield return Line(Camel(type.ToString()), Fields(type));
    }

    private static string Line(string name, IEnumerable<string> items) => $"{name}: {string.Join(", ", items.Order(StringComparer.Ordinal))}";

    private static IEnumerable<string> Properties(Type type) => type.GetProperties().Select(p => Camel(p.Name));

    private static IEnumerable<string> Relations() => typeof(CatalogBatchRelations).GetFields().Select(f => (string)f.GetRawConstantValue()!);

    /// <summary>The field table is internal, so this goes through reflection.</summary>
    private static IEnumerable<string> Fields(CatalogBatchEntryType type)
    {
        var table = typeof(CatalogBatch).Assembly.GetType("OpenOrderSystem.Core.Services.Catalog.Batches.CatalogBatchFields", throwOnError: true)!;
        var fields = (IEnumerable)table.GetMethod("For")!.Invoke(null, [type])!;
        foreach (var pair in fields)
        {
            var field = Get(pair, "Value");
            yield return $"{Get(pair, "Key")} {Get(field, "Kind")}";
        }

        static object Get(object from, string property) => from.GetType().GetProperty(property)!.GetValue(from)!;
    }

    private static string Camel(string name) => JsonNamingPolicy.CamelCase.ConvertName(name);
}
