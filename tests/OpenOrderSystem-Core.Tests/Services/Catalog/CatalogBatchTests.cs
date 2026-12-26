using System.Text.Json;
using System.Text.Json.Nodes;
using OpenOrderSystem.Core.Services.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Batches;
using OpenOrderSystem.Core.Services.Catalog.Tags;

namespace OpenOrderSystem.Core.Tests.Services.Catalog;

/// <summary>Reading catalog batches, and the checks that don't need the catalog.</summary>
public sealed class CatalogBatchTests
{
    private const string Id = "'id':'00000000-0000-0000-0000-000000000001'";
    private const string LinkIds = "'productId':'00000000-0000-0000-0000-000000000001','optionId':'00000000-0000-0000-0000-000000000002'";
    private const string Name = "'Name':{'new':'Pie'}";

    private static readonly CatalogTagRegistry Tags = new([
        new("core.highlighted", "Highlighted", "", CatalogItemType.Any, CatalogTagValueType.None, false),
        new("core.promoted_offer", "Promoted offer", "", CatalogItemType.Any, CatalogTagValueType.Items, true),
        new("test.badge", "Badge", "", CatalogItemType.Product, CatalogTagValueType.Text, true),
    ]);

    private static CatalogBatch Read(string json)
    {
        Assert.True(CatalogBatchJson.TryRead(json.Replace('\'', '"'), out var batch, out var problem), problem?.ToString());
        return batch;
    }

    private static string[] Problems(string sections) =>
        CatalogBatchValidator.Validate(Read($"{{'version':1,{sections}}}"), Tags).Select(p => p.Path).ToArray();

    private static string Example()
    {
        using var stream = typeof(CatalogBatchTests).Assembly.GetManifestResourceStream("catalog-batch-example.json")!;
        return new StreamReader(stream).ReadToEnd();
    }

    [Fact]
    public void The_documented_example_is_valid_and_survives_a_round_trip()
    {
        Assert.True(CatalogBatchJson.TryRead(Example(), out var batch, out var problem), problem?.ToString());
        Assert.Empty(CatalogBatchValidator.Validate(batch, Tags));
        Assert.Equal((5, 3, 2), (batch.Update!.Count, batch.Add!.Count, batch.Remove!.Count));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Example()), JsonNode.Parse(CatalogBatchJson.Write(batch))));
    }

    [Fact]
    public void A_missing_side_of_a_change_is_not_the_same_as_null()
    {
        var changes = Read($"{{'version':1,'update':[{{'type':'product',{Id},'values':{{'Description':{{'new':null}}}}}}]}}").Update![0].Values!;
        Assert.Equal(JsonValueKind.Undefined, changes["Description"].Previous.ValueKind);
        Assert.Equal(JsonValueKind.Null, changes["Description"].New.ValueKind);
        Assert.DoesNotContain("previous", CatalogBatchJson.Write(new CatalogBatch { Update = [new() { Values = changes }] }));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{'version':1,'updates':[]}")]                                                        // misspelled
    [InlineData("{'version':1,'update':[{'type':'pizza'}]}")]
    [InlineData("{'version':1,'update':[{'type':0}]}")]
    [InlineData("{'version':1,'update':[{'values':{'Name':{'new':'a'},'Name':{'new':'b'}}}]}")]       // repeated
    [InlineData("{'version':1,'update':[{'values':{'Name':{'old':'a','new':'b'}}}]}")]
    public void A_file_with_the_wrong_shape_is_refused(string json)
    {
        Assert.False(CatalogBatchJson.TryRead(json.Replace('\'', '"'), out _, out var problem));
        Assert.NotEmpty(problem.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void Only_the_current_version_is_supported(int version) =>
        Assert.Equal("version", Assert.Single(CatalogBatchValidator.Validate(new CatalogBatch { Version = version }, Tags)).Path);

    [Fact]
    public void An_empty_batch_is_refused() => Assert.Equal([""], Problems("'update':[]"));

    // ---- Values ----

    [Theory]
    [InlineData("variant", "'Price':{'previous':1,'new':2.5}", null)]
    [InlineData("variant", "'Price':{'previous':1,'new':-1}", ".new")]
    [InlineData("variant", "'Price':{'previous':1,'new':9.891}", ".new")]
    [InlineData("variant", "'Price':{'previous':9.891,'new':9.890}", null)]
    [InlineData("variant", "'Price':{'previous':1,'new':null}", ".new")]
    [InlineData("variant", "'Price':{'previous':1,'new':'2.5'}", ".new")]
    [InlineData("variant", "'Price':{'previous':'1','new':2}", ".previous")]
    [InlineData("variant", "'Price':{'new':2}", "")]
    [InlineData("variant", "'Price':{'previous':1}", "")]
    [InlineData("variant", "'Price':null", "")]
    [InlineData("variant", "'price':{'previous':1,'new':2}", "")]
    [InlineData("variant", "'StrikePrice':{'previous':1,'new':null}", null)]
    [InlineData("variant", "'Barcode':{'previous':null,'new':{'symbology':'EAN13','code':'123'}}", null)]
    [InlineData("variant", "'Barcode':{'previous':null,'new':{'symbology':'Morse','code':'123'}}", ".new")]
    [InlineData("variant", "'Barcode':{'previous':null,'new':'123'}", ".new")]
    [InlineData("product", "'Name':{'previous':'a','new':' '}", ".new")]
    [InlineData("product", "'GroupId':{'previous':null,'new':'nope'}", ".new")]
    [InlineData("product", "'Price':{'previous':1,'new':2}", "")]
    [InlineData("product", "'IsArchived':{'previous':true,'new':false}", null)]
    [InlineData("product", "'IsArchived':{'previous':false,'new':true}", ".new")]
    [InlineData("product", "'IsArchived':{'previous':false,'new':false}", ".previous")]
    [InlineData("option", "'Name':{'previous':'a','new':'12345678901234567890123456789012345678901'}", ".new")]
    [InlineData("option", "'PriceDelta':{'previous':1,'new':-0.5}", null)]
    [InlineData("category", "'SortPriority':{'previous':1,'new':1.5}", ".new")]
    [InlineData("category", "'ParentId':{'previous':null,'new':'00000000-0000-0000-0000-000000000001'}", ".new")]
    public void A_changed_field_has_to_exist_and_have_the_right_type(string type, string value, string? problem)
    {
        var name = value.Split('\'')[1];
        Assert.Equal(problem is null ? [] : [$"update[0].values.{name}{problem}"],
            Problems($"'update':[{{'type':'{type}',{Id},'values':{{{value}}}}}]"));
    }

    [Theory]
    [InlineData("'DefaultState':{'previous':'Optional','new':'Included'}", true)]
    [InlineData("'DefaultState':{'previous':'Optional','new':1}", false)]
    [InlineData("'DefaultState':{'previous':'Optional','new':'Always'}", false)]
    public void An_option_link_state_is_set_by_name(string value, bool valid) =>
        Assert.Equal(valid, Problems($"'update':[{{'type':'productOption',{LinkIds},'values':{{{value}}}}}]").Length == 0);

    [Fact]
    public void An_add_needs_its_required_fields_but_no_previous_values()
    {
        Assert.Empty(Problems($"'add':[{{'type':'product','values':{{{Name}}},'variants':[{{'values':{{{Name},'Price':{{'new':1}}}}}}]}}]"));
        Assert.Equal(["add[0].variants[0].values.Price", "add[0].values.Name"],
            Problems($"'add':[{{'type':'product','variants':[{{'values':{{{Name}}}}}]}}]"));
        Assert.Equal(["add[0].values.IsArchived"],
            Problems($"'add':[{{'type':'option','values':{{{Name},'IsArchived':{{'previous':true,'new':false}}}}}}]"));
    }

    [Fact]
    public void A_sku_can_only_be_given_out_once() =>
        Assert.Equal(["update[1].values.Sku.new"], Problems(
            $"'update':[{{'type':'variant',{Id},'values':{{'Sku':{{'previous':null,'new':'A1'}}}}}}," +
            "{'type':'variant','id':'00000000-0000-0000-0000-000000000002','values':{'Sku':{'previous':null,'new':'A1'}}}]"));

    // ---- Statuses ----

    [Theory]
    [InlineData("null", true)]
    [InlineData("'permanent'", true)]
    [InlineData("'2027-01-04T05:00:00Z'", true)]
    [InlineData("'2027-01-04T00:00:00-05:00'", true)]
    [InlineData("'2020-01-04T05:00:00Z'", true)] // passed: counts as not set when applied
    [InlineData("'2027-01-04T05:00:00'", false)]
    [InlineData("'2027-01-04'", false)]
    [InlineData("'Permanent'", false)]
    [InlineData("true", false)]
    public void A_status_is_null_permanent_or_a_date_with_an_offset(string value, bool valid)
    {
        Assert.Equal(valid ? [] : ["update[0].status.Hidden.new"],
            Problems($"'update':[{{'type':'product',{Id},'status':{{'Hidden':{{'previous':null,'new':{value}}}}}}}]"));
        Assert.Equal(valid ? [] : ["update[0].status.Hidden.previous"],
            Problems($"'update':[{{'type':'product',{Id},'status':{{'Hidden':{{'previous':{value},'new':null}}}}}}]"));
    }

    [Fact]
    public void Only_things_that_have_a_status_can_get_one()
    {
        const string set = "{'previous':null,'new':'permanent'}";
        Assert.Empty(Problems($"'update':[{{'type':'category',{Id},'status':{{'InternalOnly':{set}}}}}]"));
        Assert.Equal(["update[0].status.OutOfStock"], Problems($"'update':[{{'type':'category',{Id},'status':{{'OutOfStock':{set}}}}}]"));
        Assert.Equal(["update[0].status.Asleep"], Problems($"'update':[{{'type':'product',{Id},'status':{{'Asleep':{set}}}}}]"));
        Assert.Equal(["update[0].status"], Problems($"'update':[{{'type':'productOption',{LinkIds},'status':{{'Hidden':{set}}}}}]"));
    }

    // ---- Tags and metadata ----

    [Theory]
    [InlineData("product", "'core.highlighted':{'previous':null,'new':{}}", null)]
    [InlineData("product", "'core.highlighted':{'previous':null,'new':{'value':2}}", ".new")]
    [InlineData("product", "'core.highlighted':{'previous':null,'new':true}", ".new")]
    [InlineData("product", "'core.highlighted':{'previous':true,'new':null}", ".previous")]
    [InlineData("product", "'test.badge':{'previous':null,'new':{'value':'New'}}", null)]
    [InlineData("product", "'test.badge':{'previous':null,'new':{}}", ".new")]
    [InlineData("product", "'test.badge':{'previous':null,'new':{'text':'New'}}", ".new")]
    [InlineData("variant", "'test.badge':{'previous':null,'new':{'value':'New'}}", "")]
    [InlineData("product", "'gone.tag':{'previous':null,'new':{}}", "")]
    [InlineData("product", "'gone.tag':{'previous':{},'new':null}", null)] // removing one is fine
    public void Tags_follow_their_declaration(string type, string tag, string? problem) =>
        Assert.Equal(problem is null ? [] : [$"update[0].tags.{tag.Split('\'')[1]}{problem}"],
            Problems($"'update':[{{'type':'{type}',{Id},'tags':{{{tag}}}}}]"));

    [Theory]
    [InlineData("{'type':'variant','key':'cider'}", true)]
    [InlineData("{'type':'product','id':'00000000-0000-0000-0000-000000000009'}", true)]
    [InlineData("{'type':'product','key':'cider'}", false)] // cider is a variant
    [InlineData("{'type':'variant','key':'tea'}", false)]
    [InlineData("{'type':'variant','key':'cider','id':'00000000-0000-0000-0000-000000000009'}", false)]
    [InlineData("{'type':'category','key':'cider'}", false)]
    [InlineData("{'type':'variant'}", false)]
    public void A_tag_can_list_items_the_batch_adds(string item, bool valid) =>
        Assert.Equal(valid, Problems(
            $"'update':[{{'type':'product',{Id},'tags':{{'core.promoted_offer':{{'previous':null,'new':{{'value':[{item}]}}}}}}}}]," +
            $"'add':[{{'type':'product','values':{{{Name}}},'variants':[{{'key':'cider','values':{{{Name},'Price':{{'new':1}}}}}}]}}]").Length == 0);

    [Theory]
    [InlineData("category", Id)]
    [InlineData("productOption", LinkIds)]
    public void Only_catalog_items_have_tags_and_metadata(string type, string id) =>
        Assert.Equal(["update[0].tags", "update[0].metadata"], Problems(
            $"'update':[{{'type':'{type}',{id},'tags':{{'core.highlighted':{{'previous':null,'new':{{}}}}}},'metadata':{{'a.b':{{'previous':null,'new':1}}}}}}]"));

    // ---- What an entry is about ----

    [Fact]
    public void Updates_and_removes_have_to_say_what_they_are_about()
    {
        Assert.Equal(["remove[0].id", "remove[1].productId", "remove[1].optionId", "remove[2].type"],
            Problems("'remove':[{'type':'product'},{'type':'productOption'},{}]"));
        Assert.Equal(["update[0]"], Problems($"'update':[{{'type':'product',{Id}}}]"));
        Assert.Equal(["remove[0]"], Problems($"'remove':[{{'type':'product',{Id},'values':{{}}}}]"));
        Assert.Equal(["remove[0]"], Problems("'remove':[null]"));
    }

    [Fact]
    public void Two_entries_cant_be_about_the_same_thing()
    {
        const string change = "'values':{'Description':{'previous':null,'new':'x'}}";
        Assert.Equal(["remove[0]"], Problems($"'update':[{{'type':'product',{Id},{change}}}],'remove':[{{'type':'product',{Id}}}]"));
        Assert.Equal(["remove[0]"], Problems($"'add':[{{'type':'productOption',{LinkIds}}}],'remove':[{{'type':'productOption',{LinkIds}}}]"));
        Assert.Equal(["add[0].options[1]"], Problems(
            $"'add':[{{'type':'product','values':{{{Name}}},'options':[{{'optionId':'00000000-0000-0000-0000-000000000002'}},{{'optionId':'00000000-0000-0000-0000-000000000002'}}]}}]"));
    }

    // ---- Keys and relations ----

    [Fact]
    public void Relations_have_to_name_something_the_batch_adds()
    {
        const string category = "{'type':'category','key':'fall','values':{" + Name + "}}";
        string Move(string relations, string more = "") => $"'update':[{{'type':'product',{Id},'relations':{{{relations}}}{more}}}],'add':[{category}]";

        Assert.Empty(Problems(Move("'GroupKey':'fall'")));
        Assert.Equal(["update[0].relations.GroupKey"], Problems(Move("'GroupKey':'winter'")));
        Assert.Equal(["update[0].relations.ParentKey"], Problems(Move("'ParentKey':'fall'")));
        Assert.Equal(["update[0].relations.GroupKey"], Problems(Move("'GroupKey':'fall'", ",'values':{'GroupId':{'previous':null,'new':null}}")));
    }

    [Fact]
    public void Keys_are_unique_and_only_for_adds()
    {
        const string option = "{'type':'option','key':'a','values':{" + Name + "}}";
        Assert.Equal(["add[1].key"], Problems($"'add':[{option},{option}]"));
        Assert.Equal(["remove[0].key"], Problems($"'remove':[{{'type':'product','key':'a',{Id}}}]"));
        Assert.Equal(["add[0].key"], Problems($"'add':[{{'type':'productOption','key':'a',{LinkIds}}}]"));
    }

    [Fact]
    public void A_new_variant_or_link_needs_exactly_one_product()
    {
        const string values = "'values':{" + Name + ",'Price':{'new':1}}";
        const string product = "{'type':'product','key':'pie','values':{" + Name + "}}";
        const string productId = "'productId':'00000000-0000-0000-0000-000000000001'";

        Assert.Empty(Problems($"'add':[{{'type':'variant',{productId},{values}}},{product},{{'type':'variant','relations':{{'ProductKey':'pie'}},{values}}}]"));
        Assert.Equal(["add[0]"], Problems($"'add':[{{'type':'variant',{values}}}]"));
        Assert.Equal(["add[0]"], Problems($"'add':[{{'type':'variant',{productId},'relations':{{'ProductKey':'pie'}},{values}}},{product}]"));
        Assert.Equal(["add[0].variants[0]"], Problems($"'add':[{{'type':'product','values':{{{Name}}},'variants':[{{{productId},{values}}}]}}]"));
    }

    [Theory]
    [InlineData("'add':[{'type':'optionGroup','values':{'Name':{'new':'Bread'},'MaxSelections':{'new':null}}}]")]
    [InlineData("'add':[{'type':'optionGroup','values':{'Name':{'new':'Bread'},'MaxSelections':{'new':0}}}]", "add[0].values.MaxSelections.new")]
    [InlineData("'add':[{'type':'optionGroup','values':{'Name':{'new':'Bread'}},'status':{'Hidden':{'new':'permanent'}}}]", "add[0].status")]
    [InlineData("'add':[{'type':'optionGroup','values':{'Name':{'new':'Bread'}},'metadata':{'a':{'new':1}}}]", "add[0].metadata")]
    [InlineData("'add':[{'type':'category','key':'c','values':{'Name':{'new':'C'}}},{'type':'option','relations':{'GroupKey':'c'},'values':{'Name':{'new':'Bun'}}}]", "add[1].relations.GroupKey")]
    [InlineData("'remove':[{'type':'optionGroup','id':'7f8f4c1e-6d0b-4c37-9f42-0a3c5b1d2e01'}]", "remove[0]")]
    public void Option_groups_only_allow_what_they_support(string sections, params string[] paths) =>
        Assert.Equal(paths, Problems(sections));

    [Fact]
    public void New_categories_cant_be_inside_each_other()
    {
        string Category(string key, string parent) => $"{{'type':'category','key':'{key}','relations':{{'ParentKey':'{parent}'}},'values':{{{Name}}}}}";
        Assert.Equal(["add[0].relations.ParentKey", "add[1].relations.ParentKey"],
            Problems($"'add':[{Category("a", "b")},{Category("b", "a")},{Category("c", "a")}]"));
    }
}
