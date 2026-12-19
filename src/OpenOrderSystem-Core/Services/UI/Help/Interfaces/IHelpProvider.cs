// OpenOrderSystem.Core/Services/UI/Help/Interfaces/IHelpProvider.cs

namespace OpenOrderSystem.Core.Services.UI.Help.Interfaces;

/// <summary>
/// A source of help files. Core ships its files embedded (<see cref="EmbeddedHelpProvider"/>), the integrator's come
/// from <c>dataroot/help</c> (<see cref="DirectoryHelpProvider"/>), and a plugin registers its own provider, usually
/// an <see cref="EmbeddedHelpProvider"/> over the plugin's assembly.
/// </summary>
public interface IHelpProvider
{
    /// <summary>A short name for the source. Additions to another topic are listed under it unless they set a group.</summary>
    string Name { get; }

    /// <summary>What kind of source this is, which decides what its files may do.</summary>
    HelpSourceKind Kind { get; }

    /// <summary>Reads the source's help files. A file that can't be read is reported in the errors and skipped.</summary>
    HelpProviderResult Load();
}
