# The Ui/ folder

`Ui/` holds the V2 web pages. It is plain ASP.NET Core MVC (controllers, Razor views, tag helpers, model binding,
filters) arranged as **feature folders**: everything for one page or group of pages sits in one folder, instead of
being split across `Controllers/`, `Views/` and `Models/`. A small amount of glue makes MVC find things there. This page
is that glue, all of it.

```
Ui/Staff/Dashboard/Settings/Hours/
    HoursController.cs      the controller: OpenOrderSystem.Core.Ui.Staff.Dashboard.Settings.Hours
    Index.cshtml            views for its actions
    Channels.cshtml
    _WeekEditor.cshtml      partials only these views use
    HoursDtos.cs            form models
    Hours.en.help.xml       page help
```

## The rules

1. **A controller lives in a folder named after it, and its namespace matches the folder.**
   `HoursController` is in `Ui/Staff/Dashboard/Settings/Hours/`, namespace `OpenOrderSystem.Core.Ui.Staff.Dashboard.Settings.Hours`.
   The runtime only needs the namespace; the folder name is what lets Rider resolve views (see [IDE support](#ide-support)).
2. **Every UI controller has `[OosUiActiveMode("...")]`**, naming the boot modes it runs in (`run_oos` for the normal
   app). Startup fails with a list of mistakes if a controller under `Ui/` lacks it. One controller per mode can add
   `[OosUiHome]` to serve `/`.
3. **The URL is the folder.** `Ui/Staff/Dashboard/Settings/Hours/` serves `/staff/dashboard/settings/hours/{action=Index}/{id?}`
   (lowercase). There are no `[Route]` attributes to keep in step.

## Where views are found

`return View()`, `Layout = "_DashboardLayout"` and `<partial name="_HoursTabs" />` all search, in order:

1. the controller's own folder: `Ui/Staff/Dashboard/Settings/Hours/`
2. the `Shared/` folder of each folder above it, nearest first: `Ui/Staff/Dashboard/Settings/Shared/`, `Ui/Staff/Dashboard/Shared/`, `Ui/Staff/Shared/`
3. `Ui/Shared/`

So put a layout or partial in the `Shared/` folder of the highest folder whose pages use it: `_DashboardLayout` is in
`Ui/Staff/Shared/` because the dashboard and its settings pages use it. A file in a controller's own folder is only
found by that controller's views. A full path (`View("/Ui/Staff/Terminal/Setup.cshtml")`) skips the search, as usual.
Names are matched ignoring case, as compiled views always are.

## The code

| File | What it does |
|---|---|
| `Ui/UiFolder.cs` | Turns a controller's namespace into its folder. |
| `Ui/UiControllers.cs` | Finds the UI controllers at startup and checks the rules. |
| `Ui/UiControllerFeatureProvider.cs` | Leaves out UI controllers that aren't active in the current boot mode. |
| `Ui/__Extensions.cs` | Maps each controller's folder to its route. |
| `Ui/UiViewLocationExpander.cs` | The view search above. |
| `Ui/IdeViewLocations.cs`, `Ui/JetBrainsAnnotations.cs` | The same search described for Rider (no runtime effect). |

Everything else is standard MVC; the usual docs and answers apply.

**Keep it this small.** This layer decides *where things live* and nothing more. If a change would make it replace
framework behavior (model binding, tag helper or route resolution beyond folders), look for a standard way first: the
cost of a custom layout is in every contributor having to learn it.

## IDE support

**Rider / ReSharper** can't follow the namespace rule, so `Ui/IdeViewLocations.cs` lists the view locations in the
form they understand. Because every controller's folder is named after it, one line per parent folder
(`~/Ui/Staff/Dashboard/Settings/{1}/{0}.cshtml`, where `{1}` is the controller name) covers every controller in it,
plus one line per `Shared/` folder. You don't edit that file by guesswork: `UiConventionTests` fails with the exact
lines to add or remove when you add, move or delete a controller folder or a `Shared/` folder.

The attributes are declared in `Ui/JetBrainsAnnotations.cs` rather than taken from the JetBrains.Annotations package;
Rider recognizes them by name either way, and declaring them avoids a package and a restore.

**Visual Studio** doesn't check view names in `View()` or `Layout`, so it has nothing to configure and shows no false
errors for them; it also won't warn about a missing view. The tests below are what catch that, in any editor.

## Tests

`tests/OpenOrderSystem-Core.Tests/Ui/UiConventionTests.cs` checks the source tree:

- every UI controller sits in a folder named after it, in a file named after it;
- `Ui/IdeViewLocations.cs` lists exactly the folders that exist;
- every view a controller returns, named or implied by its action, can be found from that controller;
- every layout and partial a view names can be found from every controller that can render it.

Views that are known to be missing are listed in the test's `KnownMissingViews`, each with a reason. The test fails
when one of them appears, so the list only shrinks.

## Known issues

- **Two-factor management has no views.** `Ui/Auth/TwoFactor/TwoFactorController.cs` returns `Index`,
  `EnableAuthenticator` and `RecoveryCodes`, none of which exist, so those pages fail when opened. They're in
  `KnownMissingViews`.
- **Plugins can't use this layout yet.** `UiFolder` only recognizes namespaces under `OpenOrderSystem.Core.Ui`, so a
  plugin's controllers get no folder, no route and only `Ui/Shared/` for views. Plugins need a way to declare their own
  `Ui` root before they can ship pages this way.
