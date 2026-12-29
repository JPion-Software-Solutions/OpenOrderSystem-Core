using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.Logging.Abstractions;
using OpenOrderSystem.Core.Services.Config.Interfaces;
using OpenOrderSystem.Core.Ui.Staff.Dashboard.Catalog;

namespace OpenOrderSystem.Core.Tests.Services.Catalog;

/// <summary>The dashboard's review dialog: describing, applying and scheduling pending changes.</summary>
public sealed class CatalogBatchReviewTests : CatalogTestBase
{
    private CatalogController Controller()
    {
        var http = new DefaultHttpContext { User = new(new ClaimsIdentity([new(ClaimTypes.NameIdentifier, "user-1")], "test")) };
        return new CatalogController(Catalog, Catalog, TagRegistry, new Detroit(), NullLogger<CatalogController>.Instance)
        {
            ControllerContext = new() { HttpContext = http },
            TempData = new TempDataDictionary(http, new NoTempData())
        };
    }

    private async Task<(Guid Id, string Json)> PriceChange(string previous = "10")
    {
        var id = (await Add(NewProduct("Pizza", NewVariant("Large", 10m)))).Variants!.Single().Id!.Value;
        return (id, $$$$"""{"version":1,"update":[{"type":"variant","id":"{{{{id}}}}","values":{"Price":{"previous":{{{{previous}}}},"new":8.5}}}]}""");
    }

    private async Task<decimal> Price(Guid id) => (await Db().Variants.FindAsync(id))!.Price;

    private static T Body<T>(IActionResult result, int status = 200)
    {
        var (value, actual) = result is JsonResult json ? (json.Value, json.StatusCode ?? 200) : (((ObjectResult)result).Value, ((ObjectResult)result).StatusCode);
        Assert.Equal(status, actual);
        return Assert.IsType<T>(value);
    }

    [Fact]
    public async Task A_preview_uses_names_and_changes_nothing()
    {
        var (id, json) = await PriceChange();
        var preview = Body<BatchPreviewDto>(await Controller().PreviewBatch(json));

        var entry = Assert.Single(preview.Entries);
        Assert.Equal(("update[0]", "Change", "Pizza (Large)"), (entry.Path, entry.Action, entry.Title));
        Assert.Equal(new BatchChangePreviewDto("Price", "10.00", "8.50"), Assert.Single(entry.Changes));
        Assert.Empty(preview.Problems);
        Assert.Equal(10m, await Price(id));
    }

    [Fact]
    public async Task A_preview_names_new_things_and_what_they_belong_to()
    {
        var option = await AddOption("Cream");
        var preview = Body<BatchPreviewDto>(await Controller().PreviewBatch($$$$"""
            {"version":1,"add":[
              {"type":"category","key":"c","values":{"Name":{"new":"Pies"}}},
              {"type":"product","values":{"Name":{"new":"Apple"}},"relations":{"GroupKey":"c"},"status":{"Hidden":{"new":"2099-01-04T05:00:00Z"}},
               "variants":[{"values":{"Name":{"new":"Slice"},"Price":{"new":3}}}],"options":[{"optionId":"{{{{option}}}}"}]}]}
            """));

        Assert.Empty(preview.Problems);
        Assert.Equal(["Pies", "Apple", "Apple (Slice)", "Apple: Cream"], preview.Entries.Select(e => e.Title));
        var product = preview.Entries[1].Changes;
        Assert.Contains(new BatchChangePreviewDto("Category", null, "Pies"), product);
        // Midnight in Detroit, not 5 AM.
        Assert.Contains("12:00", Assert.Single(product, c => c.Label == "Hidden").New);
        Assert.Equal("add[1].variants[0]", preview.Entries[2].Path);
    }

    [Fact]
    public async Task An_invalid_batch_can_still_be_previewed()
    {
        var preview = Body<BatchPreviewDto>(await Controller().PreviewBatch("""
            {"version":1,"update":[null,{"values":{"Price":{"new":"x"}}},{"type":"variant","status":{"Hidden":{"new":5}},"tags":{"a":{"new":1}}}],"add":[null],"remove":[{}]}
            """));
        Assert.NotEmpty(preview.Problems);
        Assert.Equal(3, preview.Entries.Count);
    }

    [Fact]
    public async Task Changes_are_applied_right_away_by_default()
    {
        var (id, json) = await PriceChange();
        var controller = Controller();
        Assert.IsType<JsonResult>(await controller.SubmitBatch(new() { BatchJson = json }));
        Assert.Equal(8.5m, await Price(id));
        Assert.Empty(await Catalog.GetStoredBatches());
        Assert.NotNull(controller.TempData[CatalogController.SavedMessageKey]);
    }

    [Fact]
    public async Task Refused_changes_come_back_with_the_reasons()
    {
        var (id, json) = await PriceChange(previous: "9");
        var refused = Body<BatchRefusedDto>(await Controller().SubmitBatch(new() { BatchJson = json }), 409);
        Assert.StartsWith("update[0]", Assert.Single(refused.Problems).Path);
        Assert.Equal(10m, await Price(id));

        Body<BatchRefusedDto>(await Controller().SubmitBatch(new() { BatchJson = "nope" }), 400);
    }

    [Fact]
    public async Task Scheduled_times_are_on_the_stores_clock()
    {
        var (id, json) = await PriceChange();
        Assert.IsType<JsonResult>(await Controller().SubmitBatch(new()
        {
            BatchJson = json, Scheduled = true, Name = "Sale", ApplyAt = new(2090, 1, 4, 0, 0, 0), RevertAt = new(2090, 1, 5, 0, 0, 0)
        }));

        var stored = Assert.Single(await Catalog.GetStoredBatches());
        Assert.Equal(new DateTimeOffset(2090, 1, 4, 5, 0, 0, TimeSpan.Zero), stored.StartUtc);
        Assert.Equal(new DateTimeOffset(2090, 1, 5, 5, 0, 0, TimeSpan.Zero), stored.EndUtc);
        Assert.Equal(("Sale", "user-1"), (stored.Name, stored.CreatedById));
        Assert.Equal(10m, await Price(id));
    }

    public static TheoryData<DateTime?, DateTime?, int> BadTimes => new()
    {
        { null, null, 400 },
        { new(2020, 1, 1), null, 400 },                                // passed
        { new(2027, 3, 14, 2, 30, 0), null, 400 },                     // skipped by daylight saving time
        { new(2090, 1, 5), new DateTime(2090, 1, 4), 409 },            // ends before it starts
    };

    [Theory]
    [MemberData(nameof(BadTimes))]
    public async Task Times_that_make_no_sense_are_refused(DateTime? applyAt, DateTime? revertAt, int status)
    {
        var (_, json) = await PriceChange();
        Body<BatchRefusedDto>(await Controller().SubmitBatch(new() { BatchJson = json, Scheduled = true, Name = "Sale", ApplyAt = applyAt, RevertAt = revertAt }), status);
        Assert.Empty(await Catalog.GetStoredBatches());
    }

    private sealed class NoTempData : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private sealed class Detroit : ITimeNormalizationService
    {
        public Task<string> GetLocalTimezoneId() => Task.FromResult("America/Detroit");
        public Task<DateTimeOffset> GetLocalTime() => throw new NotSupportedException();
        public DateTimeOffset ConvertToUTC(DateTimeOffset date) => throw new NotSupportedException();
        public Task<DateTimeOffset> ConvertToLocalTime(DateTimeOffset date) => throw new NotSupportedException();
        public Task SetLocalTimezone(string ianaTimeZone) => throw new NotSupportedException();
    }
}
