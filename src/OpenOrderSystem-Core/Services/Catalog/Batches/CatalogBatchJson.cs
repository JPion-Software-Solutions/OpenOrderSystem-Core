using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenOrderSystem.Core.Services.Catalog.Batches;

/// <summary>Reads and writes batch files.</summary>
public static class CatalogBatchJson
{
    // Misspelled and repeated names are refused: ignoring them would quietly drop a change.
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    public static string Write(CatalogBatch batch) => JsonSerializer.Serialize(batch, Options);

    /// <summary>Reads a batch. This only checks its shape; use <see cref="CatalogBatchValidator"/> for the rest.</summary>
    /// <param name="problem">What's wrong with the file when this returns false.</param>
    public static bool TryRead(string json, [NotNullWhen(true)] out CatalogBatch? batch, [NotNullWhen(false)] out CatalogBatchProblem? problem)
    {
        batch = null;
        problem = null;
        try
        {
            batch = JsonSerializer.Deserialize<CatalogBatch>(json, Options);
            if (batch is not null) return true;
            problem = new("", "The file is empty.");
        }
        catch (JsonException ex) { problem = new(ex.Path ?? "", ex.Message); }
        return false;
    }
}

/// <summary>Something wrong with a batch.</summary>
/// <param name="Path">Where it is, such as <c>update[0].values.Price</c>. Empty for the batch as a whole.</param>
public sealed record CatalogBatchProblem(string Path, string Message);
