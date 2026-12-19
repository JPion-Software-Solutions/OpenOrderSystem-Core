// OpenOrderSystem.Core/Services/UI/Help/HelpDocument.cs

namespace OpenOrderSystem.Core.Services.UI.Help;

/// <summary>One parsed help file. <see cref="HelpService"/> merges them into topics.</summary>
/// <param name="File">Where it was read from, for error messages.</param>
/// <param name="Language">The file's <c>lang</c>, lower-cased.</param>
public abstract record HelpDocument(string File, string Language);

/// <summary>A file that defines a topic (<c>&lt;OosHelpTopic key="..."&gt;</c>).</summary>
public sealed record HelpTopicDocument(
    string File,
    string Language,
    string Key,
    string Title,
    string? SummaryHtml,
    IReadOnlyList<HelpEntry> Entries,
    IReadOnlyList<string> Related,
    string? DocsUrl) : HelpDocument(File, Language);

/// <summary>A file that adds entries to another topic (<c>&lt;OosHelpTopic extends="..."&gt;</c>).</summary>
/// <param name="Group">The heading the entries are listed under, or <c>null</c> to use the source's name.</param>
public sealed record HelpExtensionDocument(
    string File,
    string Language,
    string Extends,
    string? Group,
    IReadOnlyList<HelpEntry> Entries) : HelpDocument(File, Language);

/// <summary>A file of help for every page (<c>&lt;OosHelpGeneral&gt;</c>).</summary>
public sealed record HelpGeneralDocument(
    string File,
    string Language,
    string? Title,
    string BodyHtml) : HelpDocument(File, Language);

/// <summary>What a provider loaded: the files it could read, and a message for each one it couldn't.</summary>
public sealed record HelpProviderResult(IReadOnlyList<HelpDocument> Documents, IReadOnlyList<string> Errors);
