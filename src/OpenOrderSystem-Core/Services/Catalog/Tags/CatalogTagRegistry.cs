using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Services.__BuilderExtensions;
using OpenOrderSystem.Core.Services.Permissions;

namespace OpenOrderSystem.Core.Services.Catalog.Tags;

/// <summary>A declared catalog tag. See <see cref="CatalogTagAttribute"/> for what each member means.</summary>
public sealed record CatalogTagDescriptor(
    string Key,
    string DisplayName,
    string Description,
    CatalogItemType AppliesTo,
    CatalogTagValueType ValueType,
    bool ValueRequired);

/// <summary>Every declared catalog tag, core's and plugins'. Built once at startup.</summary>
public interface ICatalogTagRegistry
{
    /// <summary>Every tag, ordered by key.</summary>
    IReadOnlyList<CatalogTagDescriptor> Tags { get; }

    bool TryGet(string key, [NotNullWhen(true)] out CatalogTagDescriptor? descriptor);
}

/// <summary>The default <see cref="ICatalogTagRegistry"/>.</summary>
public sealed class CatalogTagRegistry : ICatalogTagRegistry
{
    private readonly Dictionary<string, CatalogTagDescriptor> _byKey;

    /// <summary>Creates the registry. Keys must be unique.</summary>
    public CatalogTagRegistry(IEnumerable<CatalogTagDescriptor> descriptors)
    {
        _byKey = descriptors.ToDictionary(d => d.Key, StringComparer.Ordinal);
        Tags = _byKey.Values.OrderBy(d => d.Key, StringComparer.Ordinal).ToArray();
    }

    /// <inheritdoc />
    public IReadOnlyList<CatalogTagDescriptor> Tags { get; }

    /// <inheritdoc />
    public bool TryGet(string key, [NotNullWhen(true)] out CatalogTagDescriptor? descriptor) =>
        _byKey.TryGetValue(key, out descriptor);

    /// <summary>Builds the registry from every loaded assembly that can declare tags.</summary>
    /// <exception cref="InvalidOperationException">Thrown, listing every problem, if a declaration is invalid.</exception>
    public static CatalogTagRegistry FromLoadedAssemblies()
    {
        var errors = new List<string>();
        var types = AttributedTypeScanner.CandidateTypes(typeof(ICatalogTagSet).Assembly, errors).ToList();
        return FromTypes(types, errors);
    }

    /// <summary>Builds the registry from the declarations in <paramref name="types"/>.</summary>
    /// <param name="types">The types to look for declarations in.</param>
    /// <param name="errors">Problems found so far, reported along with new ones.</param>
    public static CatalogTagRegistry FromTypes(IEnumerable<Type> types, List<string> errors)
    {
        const BindingFlags fieldFlags =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        var found = new List<(CatalogTagDescriptor Tag, string Field)>();
        foreach (var type in types)
        foreach (var field in type.GetFields(fieldFlags))
        {
            if (field.GetCustomAttribute<CatalogTagAttribute>(inherit: false) is not { } attribute) continue;

            var name = $"{type.FullName}.{field.Name} ({type.Assembly.GetName().Name})";
            if (!typeof(ICatalogTagSet).IsAssignableFrom(type))
            {
                errors.Add($"{name} has [CatalogTag] but {type.Name} does not implement {nameof(ICatalogTagSet)}.");
                continue;
            }
            if (!field.IsLiteral || field.GetRawConstantValue() is not string key)
            {
                errors.Add($"{name} has [CatalogTag] but is not a const string with a value.");
                continue;
            }

            if (!PermissionGrants.IsValidKey(key) || key.Length > CatalogTag.MaxKeyLength)
                errors.Add($"{name} has [CatalogTag] with key \"{key}\", which is not a valid tag key (two or more dot-separated " +
                           $"segments of lowercase letters, digits and underscores, each starting with a letter, {CatalogTag.MaxKeyLength} characters at most).");
            if ((attribute.AppliesTo & CatalogItemType.Any) == 0 || (attribute.AppliesTo & ~CatalogItemType.Any) != 0)
                errors.Add($"{name} has [CatalogTag] with an invalid AppliesTo.");
            if (attribute.ValueRequired && attribute.ValueType == CatalogTagValueType.None)
                errors.Add($"{name} has [CatalogTag] that requires a value but doesn't say what type.");

            found.Add((new CatalogTagDescriptor(key,
                string.IsNullOrWhiteSpace(attribute.DisplayName) ? key : attribute.DisplayName,
                attribute.Description ?? string.Empty,
                attribute.AppliesTo, attribute.ValueType, attribute.ValueRequired), name));
        }

        foreach (var group in found.GroupBy(f => f.Tag.Key, StringComparer.Ordinal).Where(g => g.Count() > 1))
            errors.Add($"Catalog tag key \"{group.Key}\" is declared more than once: {string.Join(", ", group.Select(f => f.Field))}.");

        AttributedTypeScanner.ThrowIfAny(errors, "Catalog tag registration failed:");
        return new CatalogTagRegistry(found.Select(f => f.Tag));
    }
}
