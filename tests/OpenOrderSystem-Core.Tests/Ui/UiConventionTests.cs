using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Routing;
using OpenOrderSystem.Core.Ui;

namespace OpenOrderSystem.Core.Tests.Ui;

/// <summary>
/// The Ui/ layout's rules (see docs/Ui/README.md), checked against the source tree so a broken
/// view lookup fails here instead of on the page. Lookups go through the real <see cref="UiViewLocationExpander"/>.
/// </summary>
public sealed partial class UiConventionTests
{
    /// <summary>ASP.NET Core's lookup before the expander adds the controller's folders (see UiBuilderExtensions).</summary>
    private static readonly string[] BaseLocations = ["/Ui/Shared/{0}.cshtml"];

    /// <summary>
    /// Views a controller returns that don't exist yet, as "Controller/View" with the reason. Each entry must still be
    /// missing (the test says when one can go), so the list only ever shrinks.
    /// </summary>
    private static readonly Dictionary<string, string> KnownMissingViews = new()
    {
        ["TwoFactorController/Index"] = "two-factor management views not written yet",
        ["TwoFactorController/EnableAuthenticator"] = "two-factor management views not written yet",
        ["TwoFactorController/RecoveryCodes"] = "two-factor management views not written yet",
    };

    private static readonly string ProjectRoot = FindProjectRoot();
    private static readonly string UiRoot = Path.Combine(ProjectRoot, "Ui");

    [Fact]
    public void Every_ui_controller_sits_in_a_folder_named_after_it()
    {
        var problems = new List<string>();
        foreach (var controller in UiControllers.All)
        {
            var leaf = controller.Folder.Split('/')[^1];
            if (leaf != controller.Name)
                problems.Add($"{controller.Type.Name} is in Ui/{controller.Folder}; move it to a folder named {controller.Name}.");
            else if (!File.Exists(Path.Combine(UiRoot, controller.Folder, controller.Type.Name + ".cs")))
                problems.Add($"{controller.Type.Name}: expected its file at Ui/{controller.Folder}/{controller.Type.Name}.cs " +
                             "(its namespace and its folder must match).");
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Theory]
    [InlineData("AspMvcViewLocationFormat")]
    [InlineData("AspMvcPartialViewLocationFormat")]
    [InlineData("AspMvcMasterLocationFormat")]
    public void The_ide_view_locations_list_every_ui_folder(string attribute)
    {
        var expected = UiControllers.All
            .Select(c => c.Folder.Contains('/') ? c.Folder[..c.Folder.LastIndexOf('/')] + "/" : "")
            .Select(parent => $"~/Ui/{parent}{{1}}/{{0}}.cshtml")
            .Concat(SharedFolders().Select(shared => $"~/Ui/{shared}/{{0}}.cshtml"))
            .ToHashSet();

        var declared = typeof(UiControllers).Assembly.GetCustomAttributesData()
            .Where(a => a.AttributeType.FullName == $"JetBrains.Annotations.{attribute}Attribute")
            .Select(a => (string)a.ConstructorArguments[0].Value!)
            .ToHashSet();

        var missing = expected.Except(declared).Select(f => $"add [assembly: {attribute}(\"{f}\")]");
        var stale = declared.Except(expected).Select(f => $"remove [assembly: {attribute}(\"{f}\")]");
        var problems = missing.Concat(stale).ToList();

        Assert.True(problems.Count == 0,
            "Ui/IdeViewLocations.cs is out of step with the Ui/ folders:" + Environment.NewLine +
            string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void Every_view_a_controller_returns_can_be_found()
    {
        var problems = new List<string>();
        var stillMissing = new HashSet<string>();

        foreach (var controller in UiControllers.All)
        {
            var source = File.ReadAllText(Path.Combine(UiRoot, controller.Folder, controller.Type.Name + ".cs"));
            foreach (var name in ReturnedViews(source).Distinct())
            {
                if (Find(controller, name) is not null) continue;

                var key = $"{controller.Type.Name}/{name}";
                if (KnownMissingViews.ContainsKey(key)) stillMissing.Add(key);
                else problems.Add($"{controller.Type.Name} returns view \"{name}\", which isn't in {Searched(controller, name)}.");
            }
        }

        problems.AddRange(KnownMissingViews.Keys.Except(stillMissing)
            .Select(key => $"{key} exists now: remove it from KnownMissingViews."));

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void Every_layout_and_partial_a_view_names_can_be_found()
    {
        var problems = new List<string>();
        foreach (var view in Directory.EnumerateFiles(UiRoot, "*.cshtml", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(UiRoot, view).Replace('\\', '/');
            if (relative.StartsWith("static/", StringComparison.Ordinal)) continue;

            var users = ControllersThatCanRender(relative).ToList();
            foreach (Match match in ViewReference().Matches(File.ReadAllText(view)))
            {
                var name = match.Groups["name"].Value;
                if (name.StartsWith('/') || name.StartsWith("~/", StringComparison.Ordinal))
                {
                    if (!Exists(name.TrimStart('~')))
                        problems.Add($"Ui/{relative} names {name}, which doesn't exist.");
                    continue;
                }

                foreach (var controller in users.Where(c => Find(c, name) is null))
                    problems.Add($"Ui/{relative} names \"{name}\", which {controller.Type.Name} can't find in " +
                                 $"{Searched(controller, name)}.");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    // ---- Helpers -----------------------------------------------------------------------------------------------

    /// <summary>
    /// The views a controller's source returns: <c>View("Name")</c> and <c>View(nameof(Name))</c> by name, and
    /// <c>View()</c> or <c>View(model)</c> as the action they're in. Explicit paths ("/Ui/...") are left to the
    /// layout and partial test's path check. A text scan, not a parse: it reads one action per method signature.
    /// </summary>
    private static IEnumerable<string> ReturnedViews(string source)
    {
        string? action = null;
        foreach (var line in source.Split('\n'))
        {
            if (ActionSignature().Match(line) is { Success: true } signature)
                action = signature.Groups["action"].Value;

            foreach (Match call in ViewCall().Matches(line))
            {
                if (call.Groups["literal"].Success) yield return call.Groups["literal"].Value;
                else if (call.Groups["nameof"].Success) yield return call.Groups["nameof"].Value;
                else if (!call.Groups["path"].Success && action is not null) yield return action;
            }
        }
    }

    /// <summary>A public action's signature: <c>public async Task&lt;IActionResult&gt; Name(</c> and the like.</summary>
    [GeneratedRegex("""\bpublic\s+(?:async\s+)?(?:Task<)?\w*(?:ActionResult|ViewResult)>?\s+(?<action>\w+)\s*\(""")]
    private static partial Regex ActionSignature();

    /// <summary><c>View(</c> or <c>PartialView(</c>, with what its first argument says about the view's name.</summary>
    [GeneratedRegex("""\b(?:Partial)?View\(\s*(?:"(?<path>[/~][^"]*)"|"(?<literal>[^"]+)"|nameof\((?:\w+\.)?(?<nameof>\w+)\))?""")]
    private static partial Regex ViewCall();

    /// <summary>A layout or partial named in a view: <c>Layout = "x"</c>, <c>&lt;partial name="x"</c>, <c>Partial("x")</c>.</summary>
    [GeneratedRegex("""(?:\bLayout\s*=\s*"|<partial\s[^>]*?\bname="|\bPartial(?:Async)?\(\s*"|\bRenderPartialAsync\(\s*")(?<name>[^"]+)""")]
    private static partial Regex ViewReference();

    /// <summary>
    /// The controllers whose requests can render a view: the controller of the folder it's in, or for a view in a Shared
    /// folder, every controller below that folder's parent (Ui/Shared serves them all).
    /// </summary>
    private static IEnumerable<UiController> ControllersThatCanRender(string relativeView)
    {
        var folder = Path.GetDirectoryName(relativeView)!.Replace('\\', '/');
        var parts = folder.Split('/', StringSplitOptions.RemoveEmptyEntries);

        var shared = Array.IndexOf(parts, "Shared");
        if (shared >= 0)
        {
            var scope = string.Join('/', parts[..shared]);
            return UiControllers.All.Where(c => scope.Length == 0 || c.Folder == scope ||
                                                c.Folder.StartsWith(scope + "/", StringComparison.Ordinal));
        }

        return UiControllers.All.Where(c => c.Folder == folder);
    }

    /// <summary>Where <paramref name="controller"/>'s requests look for <paramref name="name"/>, in order.</summary>
    private static IEnumerable<string> Locations(UiController controller, string name)
    {
        var action = new ActionContext(new DefaultHttpContext(), new RouteData(),
            new ControllerActionDescriptor { ControllerTypeInfo = controller.Type.GetTypeInfo(), ControllerName = controller.Name });
        var context = new ViewLocationExpanderContext(action, name, controller.Name, areaName: null, pageName: null, isMainPage: false)
        {
            Values = new Dictionary<string, string?>(), // the view engine creates this before calling expanders
        };

        var expander = new UiViewLocationExpander();
        expander.PopulateValues(context);
        return expander.ExpandViewLocations(context, BaseLocations)
            .Select(location => string.Format(location, name, controller.Name, null));
    }

    private static string? Find(UiController controller, string name) => Locations(controller, name).FirstOrDefault(Exists);

    private static string Searched(UiController controller, string name) => string.Join(", ", Locations(controller, name));

    /// <summary>
    /// Whether an app-relative path ("/Ui/x.cshtml") exists, ignoring case as the runtime's compiled-view lookup does.
    /// </summary>
    private static bool Exists(string appPath)
    {
        var path = Path.Combine(ProjectRoot, appPath.TrimStart('/'));
        var directory = Path.GetDirectoryName(path)!;
        return Directory.Exists(directory) && Directory.EnumerateFiles(directory)
            .Any(f => string.Equals(Path.GetFileName(f), Path.GetFileName(path), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Every Shared folder under Ui/, as a path from Ui/ ("Shared", "Staff/Shared").</summary>
    private static IEnumerable<string> SharedFolders() => Directory
        .EnumerateDirectories(UiRoot, "Shared", SearchOption.AllDirectories)
        .Select(d => Path.GetRelativePath(UiRoot, d).Replace('\\', '/'))
        .Where(d => !d.StartsWith("static/", StringComparison.Ordinal));

    private static string FindProjectRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "OpenOrderSystem-Core");
            if (Directory.Exists(Path.Combine(candidate, "Ui")))
                return candidate;
        }

        throw new DirectoryNotFoundException("Couldn't find src/OpenOrderSystem-Core above the test's output folder.");
    }
}
