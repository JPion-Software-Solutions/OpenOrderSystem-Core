namespace OpenOrderSystem.Core.Services.Catalog;

/// <summary>
/// Fields a partial update resets to empty. In an update DTO <see langword="null"/> means "leave unchanged", so
/// clearing a field has to be asked for by name.
/// </summary>
/// <remarks>
/// Each update method accepts only the fields its item has. Naming any other field, or one the DTO also sets,
/// is a <see cref="CatalogResultStatus.ValidationError"/>.
/// </remarks>
[Flags]
public enum CatalogClearFields
{
    None = 0,

    /// <summary>Products and media.</summary>
    Description = 1 << 0,

    /// <summary>Products.</summary>
    Keywords = 1 << 1,

    /// <summary>Products.</summary>
    CoverMedia = 1 << 2,

    /// <summary>Products.</summary>
    MediaAlbum = 1 << 3,

    /// <summary>Products, options and media: takes the item out of its group.</summary>
    Group = 1 << 4,

    /// <summary>Groups: moves the group to the top level.</summary>
    Parent = 1 << 5,

    /// <summary>Media.</summary>
    OriginalFileName = 1 << 6,

    /// <summary>Option groups: allows any number of the options.</summary>
    MaxSelections = 1 << 7,
}
