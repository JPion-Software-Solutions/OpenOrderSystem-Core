// Tells Rider and ReSharper where views, partials and layouts are, so View(), Layout and <partial> resolve in the
// editor (go to view, missing-view warnings) instead of showing as errors. Runtime lookup doesn't read this: it's
// UiViewLocationExpander, which these lines describe in a form the IDE understands. See docs/Ui/README.md.
//
// The IDE's formats can't follow namespaces, so they lean on a rule: a UI controller sits in a folder named after it
// (Ui/Staff/Dashboard/Settings/Hours/HoursController.cs). Each folder that holds such controller folders gets a
// "{1}" line; each Shared folder gets its own line. UiConventionTests fails, saying which line to add or remove,
// when a controller or Shared folder is added, moved or removed, so this list can't quietly drift.

using JetBrains.Annotations;

// Controller folders, by the folder that holds them ({1} is the controller's name, which is also its folder's name).
[assembly: AspMvcViewLocationFormat("~/Ui/{1}/{0}.cshtml")]
[assembly: AspMvcViewLocationFormat("~/Ui/Auth/{1}/{0}.cshtml")]
[assembly: AspMvcViewLocationFormat("~/Ui/Dev/{1}/{0}.cshtml")]
[assembly: AspMvcViewLocationFormat("~/Ui/Staff/{1}/{0}.cshtml")]
[assembly: AspMvcViewLocationFormat("~/Ui/Staff/Dashboard/{1}/{0}.cshtml")]
[assembly: AspMvcViewLocationFormat("~/Ui/Staff/Dashboard/Settings/{1}/{0}.cshtml")]
// Shared folders.
[assembly: AspMvcViewLocationFormat("~/Ui/Shared/{0}.cshtml")]
[assembly: AspMvcViewLocationFormat("~/Ui/Staff/Shared/{0}.cshtml")]

// Partials are looked up the same way as views.
[assembly: AspMvcPartialViewLocationFormat("~/Ui/{1}/{0}.cshtml")]
[assembly: AspMvcPartialViewLocationFormat("~/Ui/Auth/{1}/{0}.cshtml")]
[assembly: AspMvcPartialViewLocationFormat("~/Ui/Dev/{1}/{0}.cshtml")]
[assembly: AspMvcPartialViewLocationFormat("~/Ui/Staff/{1}/{0}.cshtml")]
[assembly: AspMvcPartialViewLocationFormat("~/Ui/Staff/Dashboard/{1}/{0}.cshtml")]
[assembly: AspMvcPartialViewLocationFormat("~/Ui/Staff/Dashboard/Settings/{1}/{0}.cshtml")]
[assembly: AspMvcPartialViewLocationFormat("~/Ui/Shared/{0}.cshtml")]
[assembly: AspMvcPartialViewLocationFormat("~/Ui/Staff/Shared/{0}.cshtml")]

// And so are layouts.
[assembly: AspMvcMasterLocationFormat("~/Ui/{1}/{0}.cshtml")]
[assembly: AspMvcMasterLocationFormat("~/Ui/Auth/{1}/{0}.cshtml")]
[assembly: AspMvcMasterLocationFormat("~/Ui/Dev/{1}/{0}.cshtml")]
[assembly: AspMvcMasterLocationFormat("~/Ui/Staff/{1}/{0}.cshtml")]
[assembly: AspMvcMasterLocationFormat("~/Ui/Staff/Dashboard/{1}/{0}.cshtml")]
[assembly: AspMvcMasterLocationFormat("~/Ui/Staff/Dashboard/Settings/{1}/{0}.cshtml")]
[assembly: AspMvcMasterLocationFormat("~/Ui/Shared/{0}.cshtml")]
[assembly: AspMvcMasterLocationFormat("~/Ui/Staff/Shared/{0}.cshtml")]

// The legacy areas keep ASP.NET Core's default area locations, spelled out because declaring any location may replace
// the IDE's defaults. Remove these with Areas/ before 1.0.
[assembly: AspMvcAreaViewLocationFormat("~/Areas/{2}/Views/{1}/{0}.cshtml")]
[assembly: AspMvcAreaViewLocationFormat("~/Areas/{2}/Views/Shared/{0}.cshtml")]
[assembly: AspMvcAreaPartialViewLocationFormat("~/Areas/{2}/Views/{1}/{0}.cshtml")]
[assembly: AspMvcAreaPartialViewLocationFormat("~/Areas/{2}/Views/Shared/{0}.cshtml")]
[assembly: AspMvcAreaMasterLocationFormat("~/Areas/{2}/Views/{1}/{0}.cshtml")]
[assembly: AspMvcAreaMasterLocationFormat("~/Areas/{2}/Views/Shared/{0}.cshtml")]
