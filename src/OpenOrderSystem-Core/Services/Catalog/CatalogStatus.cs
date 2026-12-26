using OpenOrderSystem.Core.Services.Catalog.Interfaces;

namespace OpenOrderSystem.Core.Services.Catalog;

/// <summary>A status <see cref="ICatalogManager.SetStatus"/> can set until a given time.</summary>
public enum CatalogStatus
{
    /// <summary>Left out of every ordering interface, staff ones included. Listed as hidden in the admin area.</summary>
    Hidden,

    /// <summary>Only staff can see and order it. Public interfaces, such as the web and kiosks, can't.</summary>
    InternalOnly,

    /// <summary>Can't be ordered. Interfaces decide whether to show it as unavailable or leave it out.</summary>
    OutOfStock
}
