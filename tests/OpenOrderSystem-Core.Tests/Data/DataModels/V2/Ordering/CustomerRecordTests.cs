using System.Text.Json;
using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;

namespace OpenOrderSystem.Core.Tests.Data.DataModels.V2.Ordering;

public sealed class CustomerRecordTests
{
    private static string ShortNameOf(string? name) => new CustomerRecord { Name = name! }.ShortName;

    [Theory]
    [InlineData("John Smith", "John S.")]
    [InlineData("john smith", "John S.")]
    [InlineData("JOHN SMITH", "John S.")]
    [InlineData("Mary Ann Smith", "Mary S.")]
    [InlineData("Ann Ann", "Ann A.")]
    [InlineData("Ronald McDonald", "Ronald M.")]
    [InlineData("sean o'brien", "Sean O.")]
    [InlineData("DeShawn Jones", "DeShawn J.")]
    public void Shortens_to_first_name_and_last_initial(string name, string expected) =>
        Assert.Equal(expected, ShortNameOf(name));

    [Theory]
    [InlineData("  john   smith ")]
    [InlineData("john\tsmith")]
    [InlineData("john smith")] // No-break space.
    public void Splits_on_any_whitespace(string name) =>
        Assert.Equal("John S.", ShortNameOf(name));

    [Theory]
    [InlineData("John Smith Jr.", "John S.")]
    [InlineData("John Smith, Sr.", "John S.")]
    [InlineData("John Smith III", "John S.")]
    [InlineData("John Smith Jr. II", "John S.")]
    public void Skips_name_suffixes(string name, string expected) =>
        Assert.Equal(expected, ShortNameOf(name));

    [Theory]
    [InlineData("Cher", "Cher")]
    [InlineData("cher", "Cher")]
    [InlineData("John Jr.", "John J.")] // With only two words, the suffix is all there is to go on.
    [InlineData("J", "J")]
    public void A_single_name_stands_alone(string name, string expected) =>
        Assert.Equal(expected, ShortNameOf(name));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void A_blank_name_gives_an_empty_string(string? name) =>
        Assert.Equal(string.Empty, ShortNameOf(name));

    [Fact]
    public void Initials_outside_the_basic_range_stay_whole()
    {
        // U+10400 (Deseret capital long I) is a surrogate pair; its lower-case form is U+10428.
        Assert.Equal("Ana \U00010400.", ShortNameOf("ana \U00010428ab"));
    }

    [Fact]
    public void Serializing_a_customer_with_no_name_doesnt_throw()
    {
        var json = JsonSerializer.Serialize(new CustomerRecord());

        Assert.Contains("\"ShortName\":\"\"", json);
    }
}
