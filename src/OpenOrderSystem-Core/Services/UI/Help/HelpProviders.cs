// OpenOrderSystem.Core/Services/UI/Help/HelpProviders.cs

using System.Reflection;
using OpenOrderSystem.Core.Services.UI.Help.Interfaces;

namespace OpenOrderSystem.Core.Services.UI.Help;

/// <summary>
/// Help files embedded in an assembly. Core embeds every <c>Ui/**/*.help.xml</c> under the resource prefix
/// <see cref="ResourcePrefix"/> (see the csproj); a plugin can do the same in its own csproj and register one of these
/// over its assembly with <see cref="HelpSourceKind.Plugin"/>.
/// </summary>
public sealed class EmbeddedHelpProvider(Assembly assembly, string name, HelpSourceKind kind = HelpSourceKind.Core)
    : IHelpProvider
{
    /// <summary>The manifest resource name prefix help files are embedded under.</summary>
    public const string ResourcePrefix = "OosHelp/";

    /// <inheritdoc />
    public string Name { get; } = name;

    /// <inheritdoc />
    public HelpSourceKind Kind { get; } = kind;

    /// <inheritdoc />
    public HelpProviderResult Load()
    {
        var documents = new List<HelpDocument>();
        var errors = new List<string>();

        foreach (var resource in assembly.GetManifestResourceNames())
        {
            if (!resource.StartsWith(ResourcePrefix, StringComparison.Ordinal)
                || !resource.EndsWith(".help.xml", StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                using var stream = assembly.GetManifestResourceStream(resource)!;
                documents.Add(HelpDocumentParser.Parse(stream, resource[ResourcePrefix.Length..]));
            }
            catch (HelpFormatException ex)
            {
                errors.Add(ex.Message);
            }
        }

        return new HelpProviderResult(documents, errors);
    }
}

/// <summary>
/// Help files in a folder, read at startup: the integrator's (<c>dataroot/help</c>). Every <c>*.xml</c> file in the
/// folder and its subfolders is read. A missing folder means no files, not an error.
/// </summary>
public sealed class DirectoryHelpProvider(string directory, string name, HelpSourceKind kind = HelpSourceKind.Integrator)
    : IHelpProvider
{
    /// <inheritdoc />
    public string Name { get; } = name;

    /// <inheritdoc />
    public HelpSourceKind Kind { get; } = kind;

    /// <inheritdoc />
    public HelpProviderResult Load()
    {
        var documents = new List<HelpDocument>();
        var errors = new List<string>();

        if (!Directory.Exists(directory))
            return new HelpProviderResult(documents, errors);

        foreach (var path in Directory.EnumerateFiles(directory, "*.xml", SearchOption.AllDirectories).Order())
        {
            var file = Path.GetRelativePath(directory, path);
            try
            {
                using var stream = File.OpenRead(path);
                documents.Add(HelpDocumentParser.Parse(stream, file));
            }
            catch (HelpFormatException ex)
            {
                errors.Add(ex.Message);
            }
            catch (IOException ex)
            {
                errors.Add($"{file}: {ex.Message}");
            }
        }

        return new HelpProviderResult(documents, errors);
    }
}
