using OpenOrderSystem.Core.Services.Permissions;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;

namespace OpenOrderSystem.Core.Permissions;

/// <summary>
/// Permissions for the dashboard's ordering pages. Taking orders at the terminal is <see cref="TerminalPermissions"/>.
/// </summary>
public class OrderingPermissions : IPermissionSet
{
    // Not staff by default: refunds and cancellations of past orders are a manager's call.
    [Permission(
        "Manage Orders",
        "Lets the user look up any order, including past ones, from the dashboard, and change, refund or cancel it.",
        DefaultRoles = [OosRoles.Admin, OosRoles.Manager])]
    public const string ManageOrders = "orders.manage";

    // Admin only: the stage chain shapes every order's path through the shop and every terminal's screen.
    [Permission(
        "Manage Order Stages",
        "Lets the user change the stages orders move through on the staff terminal: how many there are, their " +
        "names, their order and their colors.",
        DefaultRoles = [OosRoles.Admin])]
    public const string ManageStages = "orders.stages";
}
