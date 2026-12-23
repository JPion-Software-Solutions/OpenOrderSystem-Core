using OpenOrderSystem.Core.Services.Permissions;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;

namespace OpenOrderSystem.Core.Permissions;

/// <summary>Permissions for the dashboard's catalog pages: what the store sells.</summary>
public class CatalogPermissions : IPermissionSet
{
    [Permission(
        "Manage Catalog",
        "Lets the user add, change and remove products, their options, the categories they're listed in and their " +
        "pictures, including prices and whether each one can be ordered.",
        DefaultRoles = [OosRoles.Admin, OosRoles.Manager])]
    public const string ManageCatalog = "catalog.manage";

    // Separate from ManageCatalog: a promotion changes what customers pay without changing a price, so an owner
    // may want to keep it to fewer people.
    [Permission(
        "Manage Promotions",
        "Lets the user create, change and end coupons and discounts, and set when customers can use them.",
        DefaultRoles = [OosRoles.Admin, OosRoles.Manager])]
    public const string ManagePromotions = "promotions.manage";
}
