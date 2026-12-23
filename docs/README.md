# OpenOrderSystem Developer Docs

The reference for how OpenOrderSystem-Core works **as the code stands today**. If you need to know
what a service does, how to call it, or what will bite you, it should be here.

## How this folder is organized

The folder tree mirrors the source tree under `src/OpenOrderSystem-Core/`, and source paths in these docs are relative
to it. Docs for `Services/Catalog/CatalogService.cs` live under `docs/Services/Catalog/`. Each folder has a `README.md` that gives an overview of
that area and links to its topic files.

| Area | Start here |
|---|---|
| Catalog (products, variants, options, media, groups, snapshots) | [Services/Catalog](Services/Catalog/README.md) |
| Ordering (carts, order placement, queue, stages, queries, reports) | [Services/Ordering](Services/Ordering/README.md) |
| Event bus (system events, raising them, rules and actions) | [Services/EventBus](Services/EventBus/README.md) |
| Email (sending, SMTP security, templates, email settings and the keyring) | [Services/EmailService](Services/EmailService/README.md) |
| Permissions (declaring, checking, grants, roles, default roles) | [Services/Permissions](Services/Permissions/README.md) |
| Accounts and roles (the accounts people sign in with, roles and their permissions, default roles) | [Services/Accounts](Services/Accounts/README.md) |
| Pages (the `Ui/` folder: feature folders, routes, view lookup, IDE support) | [Ui](Ui/README.md) |
| Icons (icon keys, icon packs, the Default Pack) | [Services/UI/Theme/Icons](Services/UI/Theme/Icons/README.md) |
| Navigation (nav menu model, targets, policies) | [Services/UI/Nav](Services/UI/Nav/README.md) |

## Services layout

| Folder | Namespace | Contains |
|---|---|---|
| `Services/Legacy/` | `Services.Legacy` | Services from the original system (`ApplicationDbContext`, `SiteConfig`). Kept running until their V2 replacements are finished; don't build new features on them. |
| `Services/<Domain>/` | `Services.<Domain>` | V2 services grouped by domain: `Catalog`, `Config`, `Devices`, `EmailService`, `Keyring`, `Ordering`, `Permissions`, `Sms`, `UI` |

Within a domain, interfaces live in an `Interfaces/` subfolder and namespace. `Services/Sms/` predates V2 but is
carried forward and will be improved, so it's a domain rather than legacy.

## `docs` vs. Design Docs

- **`/Design Docs`** (repository root) records *intent*: designs, open questions, and the reasons
  behind decisions. It can describe things that are not built yet.
- **`docs`** (this folder) records *what the code does now*: method contracts, behavior,
  edge cases, and known issues. When the two disagree about current behavior, the code wins, and
  this folder should be updated to match it.

## Writing conventions

- **One topic per file.** Prefer several short files over one long one, and link between them.
- **Mirror the source tree.** New docs go in the folder matching the code they describe, with a
  `README.md` index per folder.
- **Document behavior, not just signatures.** Cover null handling, return statuses, side effects
  (snapshots, cache updates, cascades), and anything surprising.
- **Keep a "Known issues" section** wherever there are gaps or bugs, and remove items when they are fixed.
- **Update docs in the same change as the code.** A stale doc is worse than a missing one.
- **Status markers:** if something is designed but not implemented, say so explicitly. Do not
  document planned behavior as though it exists.
