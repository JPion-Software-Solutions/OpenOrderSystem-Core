# Grants and roles

**Source:** `Services/Permissions/PermissionGrants.cs`, `IdentityPermissionService.cs`, `PermissionDefaultsSeeder.cs`,
`OosRoles.cs`, `OosUserManager.cs`, `OosRoleManager.cs`

## What a grant is

A grant is an Identity claim of type `oos:permission` (`PermissionGrants.ClaimType`):

- a **role claim** gives it to everyone in the role (the normal case);
- a **user claim** gives it to one user directly.

Its value is one of:

| Value | Matches |
|---|---|
| `devices.enroll` | exactly that key |
| `devices.*` | every key starting with `devices.`, at any depth, including keys declared later |

There is no grant for every key: that is what `system_admin` is for (below). `*` is not a valid grant.

Matching is ordinal and case-sensitive (`PermissionGrants.Matches`). A user's permissions are the union of their
direct grants and the grants of every role they are in.

## Editing (IPermissionService)

| Method | Notes |
|---|---|
| `GrantToRoleAsync(roleName, grant)` / `GrantToUserAsync(userId, grant)` | Idempotent. A plain key must be declared; wildcards may cover areas with nothing declared yet. Malformed or undeclared → `ArgumentException` |
| `RevokeFromRoleAsync` / `RevokeFromUserAsync` | Idempotent. Any stored value can be revoked, including keys no longer declared |
| `AddUserToRoleAsync` / `RemoveUserFromRoleAsync` | Idempotent. On change, also updates the user's security stamp (Identity doesn't) |
| `GetRoleGrantsAsync` / `GetUserGrantsAsync` | Stored grants, wildcards unexpanded, ordered; `null` for a missing role/user |

Missing roles and users return a failed `IdentityResult` with code `RoleNotFound` / `UserNotFound`. Role names
match the way Identity matches them (normalized).

Nothing is refused for being risky: revoking every `users.grant` grant or granting `devices.*` to every
role is allowed. The admin UI adds the confirmation, and the account service (`IUserAccountService`) adds the
rules about who may give what: see [Accounts](../Accounts/README.md). The only refusals protect `system_admin` (below).

## Built-in roles and system_admin

`EnsureCoreUserRolesCreated` runs in `MigrateOosDatabases`, after migrations:

- **`system_admin`** is made sure of on **every** start, with the fixed id `OosRoles.SystemAdminId`. Its members hold
  every declared permission without grants. If some other role already has the name, that is logged as an error
  and startup continues.
- **`admin`, `manager`, `staff`** are created **once**, the first time an install starts (recorded as
  `PERMISSIONS:INITIAL_ROLES_CREATED` in the bootstrap config). After that they are ordinary roles: edit, rename or
  delete them freely; they aren't brought back.
- `default_admin` and `terminal_user` are legacy, replaced by `system_admin` and `staff`, and no longer created.

`system_admin` keeps the system manageable, so it is the one place the service layer refuses an admin (the freedom
to be stupid stops short of bricking the install). `OosUserManager` and `OosRoleManager` replace Identity's managers
for every caller and refuse:

| Refused | Code |
|---|---|
| Removing the last member from `system_admin` (`RemoveFromRoleAsync`, `RemoveFromRolesAsync`) | `LastSystemAdmin` |
| Deleting the last system admin's account | `LastSystemAdmin` |
| Deleting or renaming `system_admin`, or changing its claims (grants) | `ProtectedRole` |

Locking out the last system admin, or changing their password, is allowed: that's recoverable. A rename made by
setting `Name` and calling `UpdateAsync` is undone on the object as well as refused, so a later save can't write it.
People change membership through the account service, which only lets a system admin give or take away
`system_admin`, and nobody change their own roles or grants, so a `users.grant` holder can't promote themselves.

## Live lookups and caching

Checks read grants live through `IMemoryCache`, not from the sign-in cookie:

- one entry holds every role's grants (`AspNetRoleClaims`);
- one entry per user holds their role ids (`AspNetUserRoles`) and direct grants (`AspNetUserClaims`).

Both last `IdentityPermissionService.CacheLifetime` (1 minute). The service removes the affected entry whenever it
edits a grant or a membership, so its own edits apply on the next request. Edits made straight through
`UserManager`/`RoleManager` apply when the entry expires. Use `IPermissionService` for edits.

## Default roles

`PermissionDefaultsSeeder` is a hosted service that runs at startup, after migrations and the core roles exist.
For each declared key not yet seen on this install it grants the key to every role in `DefaultRoles` that exists,
then records the key as seen.

- The record is `PERMISSIONS:SEEN_KEYS` (a string array) in the **bootstrap config** (`oos.bootstrap.json`). It is
  not in the config store, which is readable from outside.
- A seen key is never granted by default again, so a revoked permission stays revoked. Keys stay recorded after
  their plugin is removed.
- A default role that doesn't exist is skipped with a warning, and the key is still marked seen. Grant it by hand.
- If a grant fails for any other reason, the key stays unseen and the next start tries again. Seeding never stops
  startup.
- Changing a key's `DefaultRoles` later has no effect on installs that have already seen it.
