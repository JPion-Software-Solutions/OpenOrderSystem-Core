# Declaring permissions

**Source:** `Services/Permissions/PermissionAttribute.cs`, `Interfaces/IPermissionSet.cs`,
`Services/__BuilderExtensions/PermissionBuilderExtensions.cs`

A permission is a `const string` field carrying `[Permission]` on a class that implements `IPermissionSet`. The
field's value is the key. Put the class with its domain (`Services/Devices/DevicePermissions.cs`), one class per
area. Plugins declare permissions the same way.

```csharp
public sealed class DevicePermissions : IPermissionSet
{
    [Permission("Enroll devices",
        "Approve a browser or machine as a device, such as a staff order terminal, and create devices while doing so.",
        DefaultRoles = ["admin"])]
    public const string Enroll = "devices.enroll";
}
```

| Argument | Meaning |
|---|---|
| `displayName` | Shown in the admin area. Blank falls back to the key. |
| `description` | What the permission allows, as help text. |
| `DefaultRoles` | Role names granted the permission the **first time this install sees the key**. See [Grants and roles](Grants.md#default-roles). Listing `system_admin` is pointless (it holds everything) and only warns; an empty list says outright that no editable role gets it by default. |

## Keys

- Two or more dot-separated segments; each segment is lowercase letters, digits and underscores, starting with a
  letter: `devices.enroll`, `orders.queue.advance`. The first segment is the **area**, which `area.*` grants cover.
- Unique across every assembly.
- Never rename a shipped key. A new key is a new permission: it gets its defaults again and existing grants of the
  old key are left orphaned.

## The startup scan

`AddOosPermissions` scans Core and every loaded assembly that references Core (same assembly filter as the other
scans, `AttributedTypeScanner.CandidateTypes`) and builds the singleton `IPermissionCatalog`. Startup fails with
one message listing every problem:

- `[Permission]` on a type that doesn't implement `IPermissionSet`
- `[Permission]` on a field that isn't a `const string` (e.g. `static readonly`, `const int`)
- a malformed key, or a key declared more than once (both declarations named)
- a blank default role name
- an assembly whose types can't be loaded

Two things are **warnings**, logged when the app starts (by `PermissionDefaultsSeeder`, prefixed `Permission scan:`),
not errors:

- `system_admin` in `DefaultRoles`: it is dropped from the descriptor.
- `[RequiresPermission(key)]` on a type or method in a scanned assembly naming a key that isn't declared. The
  endpoint denies everyone (see [Checking](Checking.md)). This is usually a leftover from a removed plugin, so it
  must not stop startup.

A `const` without `[Permission]` on a permission set is ignored. Plugins are loaded at startup only (installing or
activating one needs a restart), so load plugin assemblies before calling `AddOosPermissions`; assemblies loaded
later aren't seen.

## The catalog

`IPermissionCatalog.Permissions` lists every `PermissionDescriptor` (key, display name, description, default
roles, declaring type) ordered by key; `TryGet` looks one up, case-sensitive. The admin UI reads it to list
permissions; the policy provider and `IPermissionService` use it to reject undeclared keys.
