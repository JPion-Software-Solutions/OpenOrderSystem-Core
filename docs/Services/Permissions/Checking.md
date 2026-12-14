# Checking permissions

**Source:** `Services/Permissions/Authorization/`, `Services/Permissions/IdentityPermissionService.cs`

## On controllers and actions

```csharp
[RequiresPermission(DevicePermissions.Enroll)]
public IActionResult Enroll() { ... }
```

`[RequiresPermission(key)]` is `[Authorize(Policy = key)]` with a clearer name; either works. It can repeat, and
stacks with controller-level attributes: the user needs every permission named.

`OosPermissionPolicyProvider` replaces the default `IAuthorizationPolicyProvider`. For a declared key it builds
(once) a policy that:

1. authenticates with the Identity cookie (`IdentityConstants.ApplicationScheme`) **only**,
2. requires a signed-in user, and
3. adds a `PermissionRequirement`, met by `PermissionAuthorizationHandler` through `IPermissionService`.

Any other name goes to the default provider, so policies added through `AuthorizationOptions` still work. Then:

- A name **shaped like a permission key** but not declared gets a policy that denies everyone, Identity-only like
  the rest, and a warning is logged once. A removed plugin's leftovers give a 403, not a crash.
- Any other unknown name throws `InvalidOperationException` on the first request that needs it, so a typo in an
  ordinary policy name fails loudly.

## System admin only

```csharp
[RequiresSystemAdmin]
public IActionResult EditSystemAdmins() { ... }
```

`[RequiresSystemAdmin]` is `[Authorize(Policy = "oos:system-admin")]`. The provider builds that policy the same way
(Identity cookie only, signed-in user) with a `SystemAdminRequirement`, met by `SystemAdminAuthorizationHandler`
when `IPermissionService.IsSystemAdminAsync` is true. Use it only for what no permission may grant, above all
changing `system_admin` membership. System admins pass every permission policy too.

Unauthenticated visitors are challenged (sent to the login page); signed-in users without the permission are
forbidden (the access-denied page).

## In code and views

Inject `IPermissionService` (scoped):

| Method | Use |
|---|---|
| `HasPermissionAsync(ClaimsPrincipal, key)` | Imperative checks against `HttpContext.User`, e.g. view-only mode |
| `HasPermissionAsync(userId, key)` | Checks with no session, e.g. approving a device enrollment by password (`CheckPasswordSignInAsync` creates no session) |
| `GetPermissionsAsync(ClaimsPrincipal / userId)` | Every declared key the user has, wildcards expanded (all of them for a system admin); for showing or hiding UI |
| `IsSystemAdminAsync(ClaimsPrincipal / userId)` | Membership of `system_admin`, looked up live; false for non-Identity principals |

Checking a key that isn't declared throws `ArgumentException`.

## Only Identity logins hold permissions

`HasPermissionAsync(ClaimsPrincipal, …)` only looks at an identity that is authenticated with
`AuthenticationType == IdentityConstants.ApplicationScheme` and reads the user id from it (Identity's
`UserIdClaimType`). A device credential, an anonymous visitor, or any other scheme has no permissions, even if it
carries a user id claim. A principal carrying both a device identity and the Identity identity is judged by the
Identity one. Together with the fixed scheme in every permission policy, a device can never stand in for a staff
login.
