// OpenOrderSystem.Core/Services/UI/Help/HelpService.cs

using OpenOrderSystem.Core.Services.UI.Help.Interfaces;

namespace OpenOrderSystem.Core.Services.UI.Help;

/// <summary>
/// Merges help from every <see cref="IHelpProvider"/>. Loaded once, on first use; files are read at startup only,
/// so changes need a restart.
/// </summary>
/// <remarks>
/// <para>Rules, so one source can't break another:</para>
/// <list type="bullet">
/// <item>A topic key is defined by one source. Core and plugin topics come first; a second definition is logged
/// and ignored.</item>
/// <item>The integrator may add new topics, but never replace a core or plugin topic (in any language), since a
/// replaced topic would go out of date without anyone noticing when the feature changes. Use <c>extends</c> to add
/// to one instead.</item>
/// <item>Additions (<c>extends</c>) are appended after the topic's own entries, under the file's group or the
/// source's name. An addition for a topic that doesn't exist yet is kept, in case a plugin adds it later.</item>
/// <item>Every source may supply general help; it's shown on every page.</item>
/// </list>
/// <para>Languages fall back from <c>es-MX</c> to <c>es</c> to <c>en</c>, chosen separately for the topic, each
/// source's additions and each source's general help.</para>
/// </remarks>
public sealed class HelpService(IEnumerable<IHelpProvider> providers, ILogger<HelpService> logger) : IHelpService
{
    /// <summary>The language used when nothing better matches.</summary>
    public const string DefaultLanguage = "en";

    private readonly Lazy<Index> _index = new(() => Build(providers, logger));

    /// <inheritdoc />
    public bool HasTopic(string key) => _index.Value.Topics.ContainsKey(key);

    /// <inheritdoc />
    public HelpView GetView(string key, string? language)
    {
        var index = _index.Value;
        var languages = Fallbacks(language);

        HelpTopic? topic = null;
        if (index.Topics.TryGetValue(key, out var byLanguage) && Pick(byLanguage, languages) is { } document)
        {
            var entries = new List<HelpEntry>(document.Entries);
            foreach (var additions in index.Extensions.Where(e => e.Document.Extends == key)
                         .GroupBy(e => e.Source, e => e.Document))
            {
                if (Pick(ByLanguage(additions, a => a.Language), languages) is not { } addition) continue;
                var group = addition.Group ?? additions.Key;
                entries.AddRange(addition.Entries.Select(e => e with { Group = e.Group ?? group }));
            }

            topic = new HelpTopic(document.Key, document.Language, document.Title, document.SummaryHtml,
                entries, document.Related, document.DocsUrl);
        }

        var general = index.General
            .GroupBy(g => g.Source, g => g.Document)
            .Select(g => Pick(ByLanguage(g, d => d.Language), languages) is { } d
                ? new HelpGeneral(d.Title, d.BodyHtml, g.Key)
                : null)
            .OfType<HelpGeneral>()
            .ToList();

        return new HelpView(key, topic, general);
    }

    /// <summary>The languages to try, best first: <c>es-mx</c>, <c>es</c>, <c>en</c>.</summary>
    internal static IReadOnlyList<string> Fallbacks(string? language)
    {
        var list = new List<string>();
        if (!string.IsNullOrWhiteSpace(language))
        {
            var lower = language.Trim().ToLowerInvariant();
            list.Add(lower);
            if (lower.IndexOf('-') is > 0 and var dash) list.Add(lower[..dash]);
        }
        if (!list.Contains(DefaultLanguage)) list.Add(DefaultLanguage);
        return list;
    }

    /// <summary>The best match, or any language when none of the fallbacks exist.</summary>
    private static T? Pick<T>(IReadOnlyDictionary<string, T> byLanguage, IReadOnlyList<string> languages) where T : class
    {
        foreach (var language in languages)
            if (byLanguage.TryGetValue(language, out var match)) return match;
        return byLanguage.Values.FirstOrDefault();
    }

    /// <summary>By language, keeping the first file when a source has two in the same language.</summary>
    private static Dictionary<string, T> ByLanguage<T>(IEnumerable<T> items, Func<T, string> language)
    {
        var map = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var item in items) map.TryAdd(language(item), item);
        return map;
    }

    private sealed record Index(
        Dictionary<string, Dictionary<string, HelpTopicDocument>> Topics,
        List<(string Source, HelpExtensionDocument Document)> Extensions,
        List<(string Source, HelpGeneralDocument Document)> General);

    private static Index Build(IEnumerable<IHelpProvider> providers, ILogger logger)
    {
        var topics = new Dictionary<string, Dictionary<string, HelpTopicDocument>>(StringComparer.Ordinal);
        var owners = new Dictionary<string, (string Source, HelpSourceKind Kind)>(StringComparer.Ordinal);
        var extensions = new List<(string, HelpExtensionDocument)>();
        var general = new List<(string, HelpGeneralDocument)>();

        // Core and plugins first, so the integrator can't claim a key before them.
        foreach (var provider in providers.OrderBy(p => p.Kind == HelpSourceKind.Integrator))
        {
            var result = provider.Load();
            foreach (var error in result.Errors)
                logger.LogError("Help ({Source}): {Error} The file was skipped.", provider.Name, error);

            foreach (var document in result.Documents)
            {
                switch (document)
                {
                    case HelpTopicDocument topic:
                        if (owners.TryGetValue(topic.Key, out var owner) && owner.Source != provider.Name)
                        {
                            var hint = provider.Kind == HelpSourceKind.Integrator && owner.Kind != HelpSourceKind.Integrator
                                ? " To add to it, use extends instead of key."
                                : "";
                            logger.LogError("Help ({Source}): {File} defines topic {Key}, which {Owner} already defines. " +
                                            "It was ignored.{Hint}", provider.Name, topic.File, topic.Key, owner.Source, hint);
                            continue;
                        }

                        owners[topic.Key] = (provider.Name, provider.Kind);
                        var byLanguage = topics.TryGetValue(topic.Key, out var existing)
                            ? existing
                            : topics[topic.Key] = new Dictionary<string, HelpTopicDocument>(StringComparer.Ordinal);
                        if (!byLanguage.TryAdd(topic.Language, topic))
                            logger.LogError("Help ({Source}): {File} defines topic {Key} in {Language} a second time. " +
                                            "It was ignored.", provider.Name, topic.File, topic.Key, topic.Language);
                        break;

                    case HelpExtensionDocument extension:
                        extensions.Add((provider.Name, extension));
                        break;

                    case HelpGeneralDocument generalDocument:
                        general.Add((provider.Name, generalDocument));
                        break;
                }
            }
        }

        foreach (var (source, extension) in extensions.Where(e => !topics.ContainsKey(e.Item2.Extends)))
            logger.LogWarning("Help ({Source}): {File} adds to topic {Key}, which doesn't exist.",
                source, extension.File, extension.Extends);

        logger.LogInformation("Help: loaded {Topics} topics, {Additions} additions and {General} general sections.",
            topics.Count, extensions.Count, general.Count);

        return new Index(topics, extensions, general);
    }
}
