using OpenOrderSystem.Core.Services.Catalog;

namespace OpenOrderSystem.Core.Tests.Services.Catalog;

/// <summary>The limit on how many options of a group can be chosen.</summary>
public sealed class CatalogOptionGroupTests : CatalogTestBase
{
    [Fact]
    public async Task The_limit_can_be_set_kept_and_cleared()
    {
        var id = Ok(await Catalog.AddGroup(NewGroup("Bread") with { MaxSelections = 1 }, CatalogGroupType.Option)).Results.Single().Id!.Value;
        Assert.Equal(1, await Limit());

        Ok(await Catalog.UpdateGroup(ById(id) with { MaxSelections = 3 }, CatalogGroupType.Option));
        Assert.Equal(3, await Limit());

        Ok(await Catalog.UpdateGroup(ById(id) with { Name = "Buns" }, CatalogGroupType.Option));
        Assert.Equal(3, await Limit());

        Ok(await Catalog.UpdateGroup(ById(id), CatalogGroupType.Option, CatalogClearFields.MaxSelections));
        Assert.Null(await Limit());

        async Task<int?> Limit() => Ok(await Catalog.FindGroup(id, CatalogGroupType.Option)).Results.Single().MaxSelections;
    }

    [Theory]
    [InlineData(CatalogGroupType.Option, 0)]
    [InlineData(CatalogGroupType.Option, -1)]
    [InlineData(CatalogGroupType.Product, 1)]
    public async Task A_limit_that_makes_no_sense_is_refused(CatalogGroupType type, int max)
    {
        Assert.Equal(CatalogResultStatus.ValidationError, (await Catalog.AddGroup(NewGroup("Group") with { MaxSelections = max }, type)).Status);
        var id = Ok(await Catalog.AddGroup(NewGroup("Group"), type)).Results.Single().Id!.Value;
        Assert.Equal(CatalogResultStatus.ValidationError, (await Catalog.UpdateGroup(ById(id) with { MaxSelections = max }, type)).Status);
    }

    [Fact]
    public async Task Only_option_groups_have_a_limit_to_clear()
    {
        var id = await AddCategory("Pizzas");
        Assert.Equal(CatalogResultStatus.ValidationError,
            (await Catalog.UpdateGroup(ById(id), CatalogGroupType.Product, CatalogClearFields.MaxSelections)).Status);
    }
}
