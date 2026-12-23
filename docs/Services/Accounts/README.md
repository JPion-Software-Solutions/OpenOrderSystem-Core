# Accounts and roles

The accounts people sign in with: listing them, adding them, changing their email address, roles and individual
permissions, disabling them, resetting their passwords, and the default roles new accounts get. And roles: adding,
renaming, choosing their permissions and deleting them. The dashboard's **Users → Accounts** and **Users → Roles**
pages are the only callers so far.

**Source:** `Services/Accounts/`
**Storage:** Identity's `AspNetUsers`, `AspNetUserRoles` and `AspNetUserClaims` (through `UserManager<OosUser>` and
`IPermissionService`); the default roles in the bootstrap config, `USERS:DEFAULT_ROLE_IDS`. No tables of its own.
**Registration:** `RunOOS`: `IUserAccountService` → `UserAccountService` and `IRoleService` → `RoleService`
(scoped), `IDefaultRolesStore` → `BootstrapDefaultRolesStore` (singleton)

## Layout

| Path | Holds |
|---|---|
| `Interfaces/IUserAccountService.cs` | The service contract and its rules |
| `UserAccountService.cs` | The Identity-backed implementation |
| `UserAccount.cs` | `UserAccount`, `AccountStatus`, `NewUserAccount`, `UserAccountChanges`, `AccountAccess`, `AccountErrors` (error codes) |
| `Interfaces/IRoleService.cs`, `RoleService.cs` | Roles: the contract and the Identity-backed implementation |
| `UserRole.cs` | `UserRole`, `NewUserRole`, `UserRoleChanges`, `RoleAccess`, `RoleNames` (how names are stored) |
| `ActorAccess.cs` | The acting user and the reach rules both services share (internal) |
| `Interfaces/IDefaultRolesStore.cs`, `BootstrapDefaultRolesStore.cs` | Where the default role ids are kept |

## Service accounts are invisible

An `OosUser` with `UserFlags.ServiceAccount` belongs to an API key. This service never lists one, `GetAsync` returns
`null` for one, and every change to one fails with `AccountErrors.NotFound`. Service accounts are created and
rotated by the API key code (not built yet), straight into `AspNetUsers`; their `srv:<slug>:<id>` user names are
refused by `UserManager` on purpose. Two check constraints on `AspNetUsers` (`CK_User_KeyIsService`,
`CK_User_ServiceNoPassword`, in `OosDbContext`) keep them password-free.

## Permissions

| Permission | Lets the holder |
|---|---|
| `users.create` | Add accounts. Without `users.grant`, only with the default roles |
| `users.reset_password` | Reset passwords |
| `users.manage` | Change email addresses; disable, enable and unlock accounts |
| `users.grant` | Choose a new account's roles; change an account's roles and individual permissions |
| `roles.manage` | Add, rename, edit and delete roles, and choose the default roles. No default role: only system admins have it until someone gives it out |

The accounts page needs any of the first four (`[RequiresAnyPermission]`) and shows each person only the actions
they have. The service checks every one itself, whoever calls it, so the page's attributes are only a first gate.

## Reach: you can't act above yourself

Each check compares **effective permissions** (`IPermissionService.GetPermissionsAsync`: roles and direct grants,
wildcards expanded against the declared keys):

| Rule | Error code |
|---|---|
| The actor lacks the permission the change needs | `NotAllowed` |
| The account has a permission the actor lacks | `OutOfReach` |
| The account is a system admin's and the actor isn't one | `SystemAdminOnly` |
| Giving a role with a permission the actor lacks | `RoleOutOfReach` |
| Giving or taking away `system_admin` without being a system admin | `SystemAdminRole` |
| Giving a permission the actor lacks, or a wildcard (`devices.*`) without being a system admin | `GrantOutOfReach` |
| Adding an account with default roles that have a permission the actor lacks | `DefaultRolesOutOfReach` |
| Changing one's own roles or permissions | `OwnAccess` |
| Disabling one's own account | `OwnAccount` |
| A role or permission that doesn't exist | `UnknownRole`, `UnknownPermission` |
| Making `system_admin` a default role | `SystemAdminDefault` |
| Making a role above the actor a default (one already a default can stay) | `RoleOutOfReach` |
| The last system admin leaving the role (`OosUserManager`) | `LastSystemAdmin` |

Reach is why resetting a password needs it too: whoever sets a password can sign in as the account. The same goes
for adding one, so a holder of only `users.create` can add accounts only while the default roles are within their
reach. Taking roles or permissions away needs only reach to the account, since anything it holds the actor holds too.

Wildcards can't be given by anyone but a system admin because they also cover permissions added later, which
nobody else is known to hold. A wildcard already on an account (given by a system admin) stays when someone else
edits it: the page sends it back unchanged.

`GetAccessAsync(actorId)` returns all of this for one person as `AccountAccess`: which actions they have, the roles
and permissions they can give, the default roles and whether they're within reach, and the accounts they can act on.
The page draws itself from it.

## Default roles

The bootstrap config key `USERS:DEFAULT_ROLE_IDS` holds the role **ids** (so renaming a role keeps it), as a string
array. It's in the bootstrap config rather than the config store because the config store is readable from
outside, and this is internal. Unset, the `staff`
role is the default if it exists. Roles deleted since are skipped, and `system_admin` is never a default even if it
was stored. `SetDefaultRolesAsync` needs `roles.manage`, and each role added must be within the actor's reach. The
roles page sets them.

## Roles

Every change needs `roles.manage`. Who is in a role is changed on the account (`users.grant`), not on the role.

| Rule | Error code |
|---|---|
| Changing or deleting a role with a permission the actor lacks | `RoleOutOfReach` |
| Putting a permission the actor lacks into a role, or a wildcard without being a system admin | `GrantOutOfReach` |
| Changing or deleting `system_admin` | `ProtectedRole` (`OosRoleManager`) |
| A name that can't be stored, or is taken | `InvalidRoleName`, `DuplicateRoleName` (Identity) |

Names are stored as lowercase words joined by underscores, like the built-in `system_admin`: "Shift lead" is
stored as `shift_lead` and shown as "Shift lead" (`RoleNames`). A name that's taken however it's typed ("Manager",
"MANAGER") is refused.

Changes apply to every member at once. A wildcard or a permission that no longer exists (a retired key, or a
removed plugin's) stays when someone edits the role; a permission that no longer exists can be taken out by anyone
who can edit the role, since it matches nothing. Deleting a role revokes its grants first, so members lose them now
rather than when their cached memberships expire (up to a minute); their accounts stay. Renaming keeps the role's
id, so members and default-role status stay, but legacy pages that check roles by name don't follow it, and neither
does the `staff` fallback for unset default roles or the default roles a permission declares
(`[Permission(DefaultRoles = ...)]`, seeded by name).

## Other rules

Identity's own errors (user name taken or not allowed, password too weak) come back unchanged, so the page can show
them beside their fields. Email addresses are checked by the service, because Identity only checks them when emails
must be unique, which they aren't.

Adding an account with roles, and changing an email address, roles and permissions together, each happen in one
transaction: a refused part saves nothing.

## Listing

`QueryAsync(AccountQuery)` gives one page of accounts for the accounts page: a tab (`Active`, which includes accounts
locked for a while after wrong passwords; `Disabled`; or `All`), a sort (name either way, or email with accounts
without one last) and a page (25 by default; a page past the end gives the last), with the counts for each tab.
Status comes from the lockout end, which SQLite can't compare in SQL, so the tab, sort and page are worked out in
memory over the user rows; only the page's roles and grants are read. `GetAccessAsync` takes the accounts shown and
works out reach for those alone, since that costs a permission lookup per account.

The page carries the tab, sort and page in the URL (`?tab=disabled&sort=email&page=2`, defaults left out) and in
every form, so each change comes back to the same view (`Ui/Staff/Dashboard/Users/AccountListState.cs`).

## Disabling and locking

There's no "disabled" column. Disabling sets Identity's lockout end to `UserAccountService.DisabledUntil` (the
last day of year 9999), so every sign-in path that checks lockout refuses the account (the dashboard, the staff
terminal and the legacy API all sign in with `lockoutOnFailure`). An account with an earlier lockout end is
**Locked** after wrong passwords and unlocks by itself; `EnableAsync` clears either.

Disabling, resetting a password and changing an email address or roles update the security stamp (direct grants
apply at once, with no sign-out), so the account's
sessions end at their next stamp check, every minute (`SecurityStampValidatorOptions` in `RunOOS`). When users
change their own account, the page refreshes their sign-in so they stay signed in.

Accounts are disabled, never deleted, so orders and changes still show who made them.

## Known issues

- **Disabled is a lockout date.** Code that clears lockout directly (`UserManager.SetLockoutEndDateAsync(null)`)
  re-enables a disabled account. Go through `EnableAsync`.
- **No audit log yet.** Changes are logged (`ILogger`, with the actor's id), not recorded anywhere an admin can
  read.
- **Users can't change their own password without the reset dialog.** There's no profile page yet; the accounts
  page lets users with `users.reset_password` set their own password without the old one.
- **Lists are worked out in memory.** Every user row is read to sort and page them (see Listing); fine for a
  store's staff, worth moving into SQL if installs grow to thousands of accounts.
- **Retired permission.** `permissions.manage` was replaced by `users.grant` and `roles.manage`. Installs that
  had it keep its grant rows; they match nothing and can be revoked.
