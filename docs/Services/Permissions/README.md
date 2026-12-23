# Permissions

Decides what a signed-in staff member may do. Code declares **permissions** as constants; admins give them to
**roles** (and, rarely, straight to one user) as **grants**; controllers and code check them by key. Members of the
built-in, protected **`system_admin`** role hold every permission without any grant.

**Source:** `Services/Permissions/`  
**Storage:** Identity's `AspNetRoleClaims` and `AspNetUserClaims` (claim type `oos:permission`). No tables of its own.  
**Registration:** `AddOosPermissions` (`Services/__BuilderExtensions/PermissionBuilderExtensions.cs`), called in `RunOOS`

## Layout

| Path | Holds |
|---|---|
| `Interfaces/` | `IPermissionSet` (marker), `IPermissionCatalog` + `PermissionDescriptor`, `IPermissionService` |
| `Authorization/` | `[RequiresPermission]`, `[RequiresAnyPermission]`, `[RequiresSystemAdmin]`, `PermissionPolicies`, `OosPermissionPolicyProvider`, `PermissionRequirement` + `PermissionAuthorizationHandler`, `AnyPermissionRequirement` + `AnyPermissionAuthorizationHandler`, `SystemAdminRequirement` + `SystemAdminAuthorizationHandler` |
| *(root)* | `[Permission]`, `PermissionGrants` (claim type, key/grant rules, wildcard matching), `IdentityPermissionService`, `OosRoles` (built-in role names), `OosUserManager` / `OosRoleManager` (guard `system_admin`), `PermissionCatalog` (internal), `PermissionDefaultsSeeder` (internal) |

Permission sets live with their domain, e.g. `Services/Devices/DevicePermissions.cs`. The built-in roles are created
by `EnsureCoreUserRolesCreated` (`Extensions/AspNet/WebApplicationExtensions.cs`) during `MigrateOosDatabases`.

## Topics

- [Declaring permissions](Declaring.md): `IPermissionSet`, `[Permission]`, key rules, `DefaultRoles`, the startup scan
- [Checking permissions](Checking.md): `[RequiresPermission]`, `[RequiresSystemAdmin]`, the policy provider,
  `IPermissionService` checks, the Identity-only rule
- [Grants and roles](Grants.md): wildcards, editing grants and membership, the built-in roles and `system_admin`,
  caching, default-role seeding

## Declared permissions

| Key | Class | Default roles | Allows |
|---|---|---|---|
| `dashboard.view` | `GeneralPermissions.ViewDashboard` | admin, manager, staff | Open the staff dashboard |
| `reports.view` | `GeneralPermissions.ViewBusinessReports` | admin, manager | See sales and other business figures, on the dashboard and in reports |
| `settings.business` | `GeneralPermissions.ManageBusinessSettings` | admin, manager | Change the business name, location, address, phone and logo |
| `settings.hours` | `GeneralPermissions.ManageStoreHours` | admin, manager | Change the weekly hours, holidays and end of day |
| `settings.hours.channels` | `GeneralPermissions.ManageChannelSchedules` | admin | Change a channel's own hours (also needs `settings.hours`) |
| `settings.channels` | `GeneralPermissions.ManageOrderChannels` | admin | Change the ordering channels (page is a placeholder) |
| `settings.taxes` | `GeneralPermissions.ManageTaxesAndFees` | admin | Change taxes and fees (page is a placeholder) |
| `themes.change` | `GeneralPermissions.UserAllowThemeChange` | admin, manager, staff | Change one's own theme |
| `terminal.view` | `TerminalPermissions.ViewOrderTerminal` | admin, manager, staff | Load the staff order terminal, including its setup |
| `orders.manage` | `OrderingPermissions.ManageOrders` | admin, manager | Look up, change, refund and cancel any order (page is a placeholder) |
| `orders.stages` | `OrderingPermissions.ManageStages` | admin | Change the stage chain (page is a placeholder) |
| `catalog.manage` | `CatalogPermissions.ManageCatalog` | admin, manager | Change products, options, categories and media (pages are placeholders) |
| `promotions.manage` | `CatalogPermissions.ManagePromotions` | admin, manager | Change coupons and discounts (page is a placeholder) |
| `users.create` | `UserPermissions.CreateAccounts` | admin, manager | Add accounts; without `users.grant`, only with the default roles ([Accounts](../Accounts/README.md)) |
| `users.reset_password` | `UserPermissions.ResetPasswords` | admin, manager | Reset the password of an account within reach |
| `users.manage` | `UserPermissions.ManageAccounts` | admin | Change email addresses; disable, enable and unlock accounts within reach |
| `users.grant` | `UserPermissions.GrantAccess` | admin | Give and take away roles and individual permissions, only ones the holder has |
| `roles.manage` | `UserPermissions.ManageRoles` | none (system admins only) | Add, rename, edit and delete roles within reach, and choose the default roles |
| `devices.enroll` | `DevicePermissions.Enroll` | admin | Approve a browser or machine as a device, creating devices while doing so |
| `devices.manage` | `DevicePermissions.Manage` | admin | Rename, disable and remove enrolled devices (pages are placeholders) |
| `system.manage` | `SystemPermissions.ManageSystem` | admin | Email and SMS delivery, the keyring, plugins, backups and logs (pages are placeholders) |

Permission classes without a folder above live in `Permissions/`.

## Rules for UI code

- Every staff page and action checks a **specific permission**. Bare `[Authorize]` is only for things any account
  holder owns (their own 2FA, say), because the system may one day hold non-staff accounts. Nothing enforces this
  at startup; it is a review rule.
- Only new `Ui/*` controllers use permissions. Legacy `Areas/*` controllers keep their role checks until they are
  deleted.
- A device credential never satisfies a permission. A registered terminal still needs a signed-in user.
- A page whose actions need different permissions is gated with `[RequiresAnyPermission(...)]` (or
  `PermissionPolicies.AnyOf(...)` for a nav node), and each action still checks its own.
- Only a system admin changes who is in `system_admin`; the account service enforces it.

## Implementation status

| Component | Status | Notes |
|---|---|---|
| Declaring (`IPermissionSet`, `[Permission]`, catalog scan) | **Built** | All declaration errors reported at once at startup |
| Policies (`OosPermissionPolicyProvider`, `[RequiresPermission]`, `[RequiresAnyPermission]`) | **Built** | Any declared key is a policy name; `PermissionPolicies.AnyOf` names any-of policies |
| `IPermissionService` (`IdentityPermissionService`) | **Built** | Checks, reads, grant and membership edits |
| Default-role seeding | **Built** | Once per key per install; record in the bootstrap config |
| `system_admin` role, `[RequiresSystemAdmin]`, guarded managers | **Built** | Last member can't be removed or deleted; role can't be changed |
| Built-in roles (`system_admin` every start; `admin`, `manager`, `staff` once) | **Built** | `default_admin` and `terminal_user` are legacy and no longer created |
| Admin UI for roles and grants | Not built | Adds friction for risky edits; only system admins may change `system_admin` membership |
| Recovery-mode "reset or create a system admin" | Not built | The way back if every system admin is locked out or forgets their password |
| Startup guard for `Ui/Staff/` actions without a permission | Not planned | Decided against enforcing at boot |

## Known issues

- **The seen-keys record lives in the bootstrap config, not the database.** Pointing an install at a different or
  restored database keeps the old record, so keys already seen are not granted to that database's roles; grant
  them by hand. A fresh bootstrap config against an existing database re-grants defaults, including ones an admin
  had revoked.
- **Edits made around `IPermissionService`** (straight through `UserManager`/`RoleManager`) take up to
  `IdentityPermissionService.CacheLifetime` (1 minute) to apply.
- **Legacy `Areas/*` code still uses `default_admin` and `terminal_user`**, which are no longer created. Its
  add-to-role calls for those names fail. It is reference only until deleted.
- **The `system_admin` guards only cover `UserManager`/`RoleManager`.** Writing to the Identity tables directly
  gets past them. Two system admins removed at the same moment could both pass the last-member check.
- **Role membership changes end the user's other sessions.** `AddUserToRoleAsync`/`RemoveUserFromRoleAsync` update
  the security stamp, so the user's cookies are rejected at the next stamp check (every minute; `RunOOS` sets
  `SecurityStampValidatorOptions.ValidationInterval`). Permissions themselves apply at once either way.
