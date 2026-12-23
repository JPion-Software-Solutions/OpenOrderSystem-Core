// OpenOrderSystem.Core/Ui/Staff/Dashboard/Users/AccountListState.cs

using Microsoft.AspNetCore.Routing;
using OpenOrderSystem.Core.Services.Accounts;

namespace OpenOrderSystem.Core.Ui.Staff.Dashboard.Users;

/// <summary>
/// The accounts list's tab, sort and page, as they travel in the URL (<c>?tab=disabled&amp;sort=email&amp;page=2</c>)
/// and in each form on the page, so every action comes back to the list as it was. Defaults are left out of URLs.
/// Unknown values fall back to the defaults.
/// </summary>
/// <param name="Filter">Which tab.</param>
/// <param name="Sort">The order.</param>
/// <param name="Page">The page, from 1.</param>
public sealed record AccountListState(AccountFilter Filter, AccountSort Sort, int Page)
{
    /// <summary>The query and form field names.</summary>
    public const string TabField = "tab", SortField = "sort", PageField = "page";

    /// <summary>The state with nothing chosen: the Active tab, by name, page 1.</summary>
    public static AccountListState Default { get; } = new(AccountFilter.Active, AccountSort.Name, 1);

    /// <summary>The sort choices in the order the page offers them, with their URL values and labels.</summary>
    public static IReadOnlyList<(AccountSort Sort, string Value, string Label)> Sorts { get; } =
    [
        (AccountSort.Name, "name", "Name, A to Z"),
        (AccountSort.NameDescending, "name-desc", "Name, Z to A"),
        (AccountSort.Email, "email", "Email"),
    ];

    /// <summary>The tabs in the order the page shows them, with their URL values and labels.</summary>
    public static IReadOnlyList<(AccountFilter Filter, string Value, string Label)> Tabs { get; } =
    [
        (AccountFilter.Active, "active", "Active"),
        (AccountFilter.Disabled, "disabled", "Disabled"),
        (AccountFilter.All, "all", "All"),
    ];

    /// <summary>The state in a request: from the form on a post, from the query string otherwise.</summary>
    public static AccountListState From(HttpRequest request)
    {
        string? Read(string field) => request.HasFormContentType && request.Form.ContainsKey(field)
            ? request.Form[field].ToString()
            : request.Query[field].ToString();

        return new AccountListState(
            Tabs.FirstOrDefault(t => t.Value == Read(TabField), Tabs[0]).Filter,
            Sorts.FirstOrDefault(s => s.Value == Read(SortField), Sorts[0]).Sort,
            int.TryParse(Read(PageField), out var page) && page > 0 ? page : 1);
    }

    /// <summary>The service query for this state.</summary>
    public AccountQuery ToQuery() => new(Filter, Sort, Page);

    /// <summary>The URL value of the tab.</summary>
    public string TabValue => Tabs.First(t => t.Filter == Filter).Value;

    /// <summary>The URL value of the sort.</summary>
    public string SortValue => Sorts.First(s => s.Sort == Sort).Value;

    /// <summary>The route values for a link or redirect to this state, leaving out the defaults.</summary>
    public RouteValueDictionary RouteValues()
    {
        var values = new RouteValueDictionary();
        if (Filter != Default.Filter) values[TabField] = TabValue;
        if (Sort != Default.Sort) values[SortField] = SortValue;
        if (Page != 1) values[PageField] = Page;
        return values;
    }
}
