// OpenOrderSystem.Core/Services/UI/Help/HelpModels.cs

namespace OpenOrderSystem.Core.Services.UI.Help;

/// <summary>Where help came from. Decides what it may do; see <see cref="HelpService"/>.</summary>
public enum HelpSourceKind
{
    /// <summary>Shipped with Open Order System.</summary>
    Core,

    /// <summary>Shipped with a plugin.</summary>
    Plugin,

    /// <summary>
    /// Added by whoever deployed this install (files in <c>dataroot/help</c>). May add new topics, add entries to
    /// existing ones and add general help, but never replace a core or plugin topic.
    /// </summary>
    Integrator,
}

/// <summary>One term in a topic.</summary>
/// <param name="Id">Unique within its topic.</param>
/// <param name="Term">The term, as plain text.</param>
/// <param name="BodyHtml">The explanation, as HTML built only from the allowed help markup.</param>
/// <param name="Target">
/// A <c>data-help</c> id on the page that "Show me" highlights, or <c>null</c> for an entry with nothing to point at.
/// </param>
/// <param name="Group">A heading to list the entry under, or <c>null</c> for the topic's own entries.</param>
public sealed record HelpEntry(string Id, string Term, string BodyHtml, string? Target, string? Group);

/// <summary>Help for one page, in one language, with any additions from other sources merged in.</summary>
/// <param name="Key">The topic key, usually the page's nav node key.</param>
/// <param name="Language">The language the topic was resolved in, such as <c>en</c>.</param>
/// <param name="Title">Plain text.</param>
/// <param name="SummaryHtml">Allowed help markup as HTML, or <c>null</c>.</param>
/// <param name="Entries">The topic's entries, then additions from other sources under their group.</param>
/// <param name="Related">Keys of other topics to offer under "See also".</param>
/// <param name="DocsUrl">A link to fuller documentation, or <c>null</c>.</param>
public sealed record HelpTopic(
    string Key,
    string Language,
    string Title,
    string? SummaryHtml,
    IReadOnlyList<HelpEntry> Entries,
    IReadOnlyList<string> Related,
    string? DocsUrl);

/// <summary>Help shown on every page, such as how to reach support.</summary>
/// <param name="Title">Plain text, or <c>null</c>.</param>
/// <param name="BodyHtml">Allowed help markup as HTML.</param>
/// <param name="Source">The name of the source that supplied it.</param>
public sealed record HelpGeneral(string? Title, string BodyHtml, string Source);

/// <summary>What the help panel shows for a key: the topic if there is one, and the general help.</summary>
/// <param name="Key">The key that was asked for.</param>
/// <param name="Topic">The resolved topic, or <c>null</c> when there's no help for the key yet.</param>
/// <param name="General">General help from every source that has some.</param>
public sealed record HelpView(string Key, HelpTopic? Topic, IReadOnlyList<HelpGeneral> General);
