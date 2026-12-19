// OpenOrderSystem.Core/API/V2/Help/HelpEndpoints.cs

using Microsoft.AspNetCore.Http.Headers;
using OpenOrderSystem.Core.Permissions;
using OpenOrderSystem.Core.Services.UI.Help;
using OpenOrderSystem.Core.Services.UI.Help.Interfaces;

namespace OpenOrderSystem.Core.API.V2.Help;

/// <summary>
/// <c>GET /api/v2/help/topics/{key}</c>: what the help panel shows for a topic key. Open to anyone who can use the
/// dashboard (<see cref="GeneralPermissions.ViewDashboard"/>); help isn't secret, but an integrator's contact details
/// shouldn't be public.
/// </summary>
public static class HelpEndpoints
{
    /// <summary>Maps the help routes.</summary>
    public static WebApplication MapHelpEndpoints(this WebApplication app)
    {
        app.MapGet("/api/v2/help/topics/{key}", GetTopic)
            .RequireAuthorization(GeneralPermissions.ViewDashboard);
        return app;
    }

    /// <summary>The topic in the best language (<c>?lang=</c>, else Accept-Language, else English), plus general help.</summary>
    private static IResult GetTopic(string key, string? lang, HttpRequest request, IHelpService help)
    {
        var view = help.GetView(key, lang ?? PreferredLanguage(request.GetTypedHeaders()));
        return Results.Json(new HelpViewDto(
            view.Key,
            view.Topic is { } topic
                ? new HelpTopicDto(
                    topic.Key,
                    topic.Language,
                    topic.Title,
                    topic.SummaryHtml,
                    topic.Entries.Select(e => new HelpEntryDto(e.Id, e.Term, e.BodyHtml, e.Target, e.Group)).ToList(),
                    topic.Related.Where(help.HasTopic)
                        .Select(r => new HelpRelatedDto(r, help.GetView(r, topic.Language).Topic!.Title))
                        .ToList(),
                    topic.DocsUrl)
                : null,
            view.General.Select(g => new HelpGeneralDto(g.Title, g.BodyHtml, g.Source)).ToList()));
    }

    private static string? PreferredLanguage(RequestHeaders headers) =>
        headers.AcceptLanguage
            .Where(l => l.Value.HasValue && l.Value.Value != "*")
            .OrderByDescending(l => l.Quality ?? 1)
            .Select(l => l.Value.Value)
            .FirstOrDefault();

    private sealed record HelpViewDto(string Key, HelpTopicDto? Topic, IReadOnlyList<HelpGeneralDto> General);

    private sealed record HelpTopicDto(
        string Key,
        string Language,
        string Title,
        string? SummaryHtml,
        IReadOnlyList<HelpEntryDto> Entries,
        IReadOnlyList<HelpRelatedDto> Related,
        string? DocsUrl);

    private sealed record HelpEntryDto(string Id, string Term, string BodyHtml, string? Target, string? Group);

    private sealed record HelpRelatedDto(string Key, string Title);

    private sealed record HelpGeneralDto(string? Title, string BodyHtml, string Source);
}
