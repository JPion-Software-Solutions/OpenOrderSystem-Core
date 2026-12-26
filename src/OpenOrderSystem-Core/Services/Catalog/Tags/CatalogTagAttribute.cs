using OpenOrderSystem.Core.Services.__BuilderExtensions;

namespace OpenOrderSystem.Core.Services.Catalog.Tags;

/// <summary>
/// Declares a catalog tag. Goes on a <c>const string</c> field of a class implementing <see cref="ICatalogTagSet"/>;
/// the field's value is the tag key.
/// </summary>
/// <remarks>
/// <para>
/// Declare a tag only when some code acts on it. Information about an item, such as calories, belongs in its metadata,
/// which needs no declaration.
/// </para>
/// <para>
/// <see cref="OrderingBuilderExtensions.AddOosCatalogServices"/> finds these fields at startup and builds the
/// <see cref="ICatalogTagRegistry"/>. A key has the same format as a permission key: two or more dot-separated segments
/// of lowercase letters, digits and underscores, each starting with a letter, such as <c>loyalty.double_points</c>.
/// Startup fails, listing every problem, if a key is malformed or shared.
/// </para>
/// </remarks>
/// <param name="displayName">The name shown in the admin area. Falls back to the key when blank.</param>
/// <param name="description">What the tag makes the system do, for help text in the admin area.</param>
[AttributeUsage(AttributeTargets.Field, Inherited = false, AllowMultiple = false)]
public sealed class CatalogTagAttribute(string displayName, string description) : Attribute
{
    public string DisplayName { get; } = displayName;

    public string Description { get; } = description;

    /// <summary>The kinds of item the tag can go on. Any, unless set.</summary>
    public CatalogItemType AppliesTo { get; set; } = CatalogItemType.Any;

    /// <summary>What value the tag takes. None, unless set.</summary>
    public CatalogTagValueType ValueType { get; set; } = CatalogTagValueType.None;

    /// <summary>Whether the tag can't be set without a value.</summary>
    public bool ValueRequired { get; set; }
}

/// <summary>What a tag's value can hold.</summary>
public enum CatalogTagValueType
{
    /// <summary>The tag takes no value.</summary>
    None,

    /// <summary>A JSON string that isn't blank.</summary>
    Text,

    /// <summary>A JSON number.</summary>
    Number,

    /// <summary>
    /// A list of catalog items (<see cref="Dto.CatalogItemRef"/>). They have to exist when the tag is set. Reads leave
    /// out any the read itself wouldn't return, such as hidden ones.
    /// </summary>
    Items
}

/// <summary>
/// Marks a class that declares catalog tags, each a <c>const string</c> field with <see cref="CatalogTagAttribute"/>.
/// Plugins declare theirs the same way. The interface has no members.
/// </summary>
public interface ICatalogTagSet;
