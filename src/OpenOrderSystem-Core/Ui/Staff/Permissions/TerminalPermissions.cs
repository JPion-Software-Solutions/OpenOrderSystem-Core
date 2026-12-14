using OpenOrderSystem.Core.Services.Permissions;
using OpenOrderSystem.Core.Services.Permissions.Interfaces;

namespace OpenOrderSystem.Core.Ui.Staff.Permissions;

public class TerminalPermissions: IPermissionSet
{
    [Permission(
        "View Order Terminal",
        "Allows the user to load the order terminal.",
        DefaultRoles = ["admin", "manager", "staff"]
    )]
    public const string ViewOrderTerminal = "terminal.view";
}