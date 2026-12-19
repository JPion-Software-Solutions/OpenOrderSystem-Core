// OpenOrderSystem.Core/Services/UI/Help/HelpDocumentParser.cs

using System.Net;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

namespace OpenOrderSystem.Core.Services.UI.Help;

/// <summary>
/// Reads a help file: validates it against <c>Ui/Help/OosHelp.xsd</c>, checks the rules the schema can't express,
/// and turns its rich text into HTML.
/// </summary>
/// <remarks>
/// Only the help markup the schema allows becomes HTML, and all text is encoded, so a help file can't inject
/// scripts or styles. Links must be http(s) or a site path; external ones are marked
/// <c>data-confirm-external</c>, so the dashboard asks before leaving.
/// </remarks>
public static class HelpDocumentParser
{
    /// <summary>The manifest resource name of the embedded schema (set in the csproj).</summary>
    public const string SchemaResourceName = "OosHelp/OosHelp.xsd";

    private static readonly Lazy<XmlSchemaSet> Schemas = new(LoadSchemas);

    private static readonly HashSet<string> PlainTags = ["p", "ul", "ol", "li", "strong", "em", "code", "kbd"];

    /// <summary>Parses one help file.</summary>
    /// <param name="content">The file.</param>
    /// <param name="file">Where it came from, for error messages.</param>
    /// <exception cref="HelpFormatException">The file isn't valid help.</exception>
    public static HelpDocument Parse(Stream content, string file)
    {
        var settings = new XmlReaderSettings
        {
            ValidationType = ValidationType.Schema,
            Schemas = Schemas.Value,
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
        };

        XDocument xml;
        try
        {
            using var reader = XmlReader.Create(content, settings);
            // Whitespace between inline elements ("the <strong>x</strong> <em>y</em>") is meaningful.
            xml = XDocument.Load(reader, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
        }
        catch (Exception ex) when (ex is XmlException or XmlSchemaValidationException)
        {
            throw new HelpFormatException($"{file}: {ex.Message}", ex);
        }

        var root = xml.Root!;
        var language = Attr(root, "lang")!.ToLowerInvariant();

        if (root.Name.LocalName == "OosHelpGeneral")
        {
            return new HelpGeneralDocument(file, language, Text(root.Element("title")), Rich(root.Element("body")!, file));
        }

        var key = Attr(root, "key");
        var extends = Attr(root, "extends");
        if ((key is null) == (extends is null))
            throw Error(file, root, "an <OosHelpTopic> needs exactly one of key and extends.");

        var entries = root.Elements("entry").Select(e => ParseEntry(e, file)).ToList();

        if (extends is not null)
        {
            foreach (var name in new[] { "title", "summary", "related", "docs" })
                if (root.Element(name) is { } element)
                    throw Error(file, element, $"<{name}> belongs on a topic with key, not one that extends another.");

            return new HelpExtensionDocument(file, language, extends, Attr(root, "group"), entries);
        }

        var title = Text(root.Element("title"))
                    ?? throw Error(file, root, "a topic with key needs a <title>.");
        var docs = root.Element("docs") is { } docsElement ? CheckHref(Attr(docsElement, "href")!, file, docsElement) : null;

        return new HelpTopicDocument(
            file,
            language,
            key!,
            title,
            root.Element("summary") is { } summary ? Rich(summary, file) : null,
            entries,
            root.Elements("related").Select(r => Attr(r, "topic")!).ToList(),
            docs);
    }

    private static HelpEntry ParseEntry(XElement entry, string file) => new(
        Attr(entry, "id")!,
        Text(entry.Element("term"))!,
        Rich(entry.Element("body")!, file),
        Attr(entry, "target"),
        Attr(entry, "group"));

    /// <summary>Turns an element's rich text into HTML. Only the allowed tags survive; text is encoded.</summary>
    private static string Rich(XElement element, string file)
    {
        var html = new StringBuilder();
        foreach (var node in element.Nodes())
            Write(node, html, file);
        return html.ToString().Trim();
    }

    private static void Write(XNode node, StringBuilder html, string file)
    {
        switch (node)
        {
            case XText text:
                html.Append(WebUtility.HtmlEncode(text.Value));
                break;

            case XElement { Name.LocalName: "br" }:
                html.Append("<br>");
                break;

            case XElement { Name.LocalName: "a" } link:
                var href = CheckHref(Attr(link, "href")!, file, link);
                var external = href.StartsWith("http", StringComparison.OrdinalIgnoreCase);
                html.Append("<a href=\"").Append(WebUtility.HtmlEncode(href)).Append('"');
                if (external)
                    html.Append(" data-confirm-external target=\"_blank\" rel=\"noopener noreferrer\"");
                html.Append('>');
                foreach (var child in link.Nodes()) Write(child, html, file);
                html.Append("</a>");
                break;

            case XElement element when PlainTags.Contains(element.Name.LocalName):
                var tag = element.Name.LocalName;
                html.Append('<').Append(tag).Append('>');
                foreach (var child in element.Nodes()) Write(child, html, file);
                html.Append("</").Append(tag).Append('>');
                break;

            case XElement other:
                // The schema stops this; kept so a schema change can't quietly let markup through.
                throw Error(file, other, $"<{other.Name.LocalName}> isn't allowed in help text.");

            // Comments and processing instructions are dropped.
        }
    }

    /// <summary>Allows http(s) URLs and site paths ("/..."), nothing else (no javascript:, no "//host").</summary>
    private static string CheckHref(string href, string file, XElement element)
    {
        var value = href.Trim();
        var sitePath = value.StartsWith('/') && !value.StartsWith("//");
        var web = Uri.TryCreate(value, UriKind.Absolute, out var uri)
                  && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
        if (!sitePath && !web)
            throw Error(file, element, $"the link \"{value}\" must be http(s) or a site path starting with \"/\".");
        return value;
    }

    private static string? Attr(XElement element, string name) =>
        element.Attribute(name)?.Value is { Length: > 0 } value ? value.Trim() : null;

    private static string? Text(XElement? element) =>
        element?.Value is { } value && !string.IsNullOrWhiteSpace(value)
            ? string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            : null;

    private static HelpFormatException Error(string file, XObject at, string message)
    {
        var line = at is IXmlLineInfo info && info.HasLineInfo() ? $" (line {info.LineNumber})" : "";
        return new HelpFormatException($"{file}{line}: {message}");
    }

    private static XmlSchemaSet LoadSchemas()
    {
        using var stream = typeof(HelpDocumentParser).Assembly.GetManifestResourceStream(SchemaResourceName)
                           ?? throw new InvalidOperationException($"The help schema resource {SchemaResourceName} is missing.");
        var set = new XmlSchemaSet { XmlResolver = null };
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { XmlResolver = null });
        set.Add(null, reader);
        set.Compile();
        return set;
    }
}

/// <summary>A help file that isn't valid. The message names the file and, where known, the line.</summary>
public sealed class HelpFormatException(string message, Exception? inner = null) : Exception(message, inner);
