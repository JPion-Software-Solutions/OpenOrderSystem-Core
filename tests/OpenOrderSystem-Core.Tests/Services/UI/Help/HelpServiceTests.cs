using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using OpenOrderSystem.Core.Services.UI.Help;
using OpenOrderSystem.Core.Services.UI.Help.Interfaces;

namespace OpenOrderSystem.Core.Tests.Services.UI.Help;

/// <summary>Help files parse safely, and sources merge without being able to break each other.</summary>
public class HelpServiceTests
{
    private const string CoreOrders = """
        <OosHelpTopic key="orders" lang="en">
            <title>Orders</title>
            <summary><p>Everything waiting.</p></summary>
            <entry id="filter" target="orders.filter">
                <term>Filter bar</term>
                <body><p>Narrow by <strong>stage</strong> <em>or</em> slot.</p></body>
            </entry>
        </OosHelpTopic>
        """;

    private static HelpDocument Parse(string xml) =>
        HelpDocumentParser.Parse(new MemoryStream(Encoding.UTF8.GetBytes(xml)), "test.help.xml");

    private static HelpService Service(params IHelpProvider[] providers) =>
        new(providers, NullLogger<HelpService>.Instance);

    [Fact]
    public void CoreHelpFiles_AllParse()
    {
        var result = new EmbeddedHelpProvider(typeof(HelpService).Assembly, "core").Load();

        Assert.Empty(result.Errors);
        Assert.Contains(result.Documents, d => d is HelpTopicDocument { Key: "dashboard" });
    }

    [Fact]
    public void Parse_RendersAllowedMarkup_AndKeepsSpaceBetweenInlineElements()
    {
        var topic = Assert.IsType<HelpTopicDocument>(Parse(CoreOrders));

        Assert.Equal("<p>Narrow by <strong>stage</strong> <em>or</em> slot.</p>", topic.Entries[0].BodyHtml);
        Assert.Equal("orders.filter", topic.Entries[0].Target);
    }

    [Fact]
    public void Parse_EncodesText()
    {
        var general = Assert.IsType<HelpGeneralDocument>(Parse("""
            <OosHelpGeneral lang="en"><body>Use &lt;script&gt; &amp; you'll see it as text.</body></OosHelpGeneral>
            """));

        Assert.Equal("Use &lt;script&gt; &amp; you&#39;ll see it as text.", general.BodyHtml);
    }

    [Fact]
    public void Parse_MarksExternalLinks_AndKeepsSitePaths()
    {
        var general = Assert.IsType<HelpGeneralDocument>(Parse("""
            <OosHelpGeneral lang="en"><body><a href="https://example.com/">Docs</a> <a href="/dashboard">Home</a></body></OosHelpGeneral>
            """));

        Assert.Contains("<a href=\"https://example.com/\" data-confirm-external", general.BodyHtml);
        Assert.Contains("<a href=\"/dashboard\">Home</a>", general.BodyHtml);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("//evil.example/")]
    [InlineData("data:text/html,hi")]
    public void Parse_RejectsUnsafeLinks(string href)
    {
        var xml = $"""<OosHelpGeneral lang="en"><body><a href="{href}">x</a></body></OosHelpGeneral>""";

        Assert.Throws<HelpFormatException>(() => Parse(xml));
    }

    [Theory]
    [InlineData("""<OosHelpGeneral lang="en"><body><script>alert(1)</script></body></OosHelpGeneral>""")]
    [InlineData("""<OosHelpGeneral lang="en"><body><p style="color:red">x</p></body></OosHelpGeneral>""")]
    [InlineData("""<OosHelpTopic lang="en"><title>No key or extends</title></OosHelpTopic>""")]
    [InlineData("""<OosHelpTopic key="a" extends="b" lang="en"><title>Both</title></OosHelpTopic>""")]
    [InlineData("""<OosHelpTopic key="a" lang="en"></OosHelpTopic>""")]
    [InlineData("""<OosHelpTopic extends="a" lang="en"><title>Not allowed here</title></OosHelpTopic>""")]
    public void Parse_RejectsInvalidFiles(string xml)
    {
        Assert.Throws<HelpFormatException>(() => Parse(xml));
    }

    [Fact]
    public void Integrator_CannotReplaceCoreTopic()
    {
        var service = Service(
            Provider("core", HelpSourceKind.Core, CoreOrders),
            Provider("Support", HelpSourceKind.Integrator,
                """<OosHelpTopic key="orders" lang="en"><title>Replaced</title></OosHelpTopic>"""));

        Assert.Equal("Orders", service.GetView("orders", "en").Topic!.Title);
    }

    [Fact]
    public void Integrator_CanAddNewTopics()
    {
        var service = Service(Provider("Support", HelpSourceKind.Integrator,
            """<OosHelpTopic key="acme:kiosk" lang="en"><title>Kiosk</title></OosHelpTopic>"""));

        Assert.True(service.HasTopic("acme:kiosk"));
    }

    [Fact]
    public void Additions_AreAppendedUnderTheirGroup()
    {
        var service = Service(
            Provider("core", HelpSourceKind.Core, CoreOrders),
            Provider("Support", HelpSourceKind.Integrator,
                """
                <OosHelpTopic extends="orders" lang="en">
                    <entry id="refunds"><term>Refunds</term><body>Call Acme.</body></entry>
                </OosHelpTopic>
                """,
                """
                <OosHelpTopic extends="orders" group="Acme tips" lang="en">
                    <entry id="tip"><term>Tip</term><body>Hi.</body></entry>
                </OosHelpTopic>
                """));

        var entries = service.GetView("orders", "en").Topic!.Entries;

        Assert.Equal(["filter", "refunds"], entries.Take(2).Select(e => e.Id));
        Assert.Null(entries[0].Group);
        Assert.Equal("Support", entries[1].Group);
    }

    [Fact]
    public void Language_FallsBackFromRegionToBaseToEnglish()
    {
        var service = Service(Provider("core", HelpSourceKind.Core,
            CoreOrders,
            """<OosHelpTopic key="orders" lang="es"><title>Pedidos</title></OosHelpTopic>"""));

        Assert.Equal("Pedidos", service.GetView("orders", "es-MX").Topic!.Title);
        Assert.Equal("Orders", service.GetView("orders", "fr-FR").Topic!.Title);
        Assert.Equal("Orders", service.GetView("orders", null).Topic!.Title);
    }

    [Fact]
    public void GeneralHelp_ComesWithEveryView_EvenWithoutATopic()
    {
        var service = Service(Provider("Support", HelpSourceKind.Integrator,
            """<OosHelpGeneral lang="en"><title>Support</title><body>Call 555-0100.</body></OosHelpGeneral>"""));

        var view = service.GetView("no-such-page", "en");

        Assert.Null(view.Topic);
        Assert.Equal("Call 555-0100.", Assert.Single(view.General).BodyHtml);
    }

    [Fact]
    public void BrokenFile_IsSkipped_AndTheRestLoad()
    {
        var service = Service(Provider("core", HelpSourceKind.Core, CoreOrders, "<not-help />"));

        Assert.True(service.HasTopic("orders"));
    }

    private static IHelpProvider Provider(string name, HelpSourceKind kind, params string[] files) =>
        new InMemoryProvider(name, kind, files);

    private sealed class InMemoryProvider(string name, HelpSourceKind kind, string[] files) : IHelpProvider
    {
        public string Name => name;
        public HelpSourceKind Kind => kind;

        public HelpProviderResult Load()
        {
            var documents = new List<HelpDocument>();
            var errors = new List<string>();
            foreach (var file in files)
            {
                try { documents.Add(Parse(file)); }
                catch (HelpFormatException ex) { errors.Add(ex.Message); }
            }
            return new HelpProviderResult(documents, errors);
        }
    }
}
