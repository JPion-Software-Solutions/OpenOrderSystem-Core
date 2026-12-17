// OpenOrderSystem.Core/Services/UI/Theme/Icons/IconResolverService.cs

using Microsoft.AspNetCore.Html;
using OpenOrderSystem.Core.Services.UI.Theme.Icons.Interface;

namespace OpenOrderSystem.Core.Services.UI.Theme.Icons;

/// <summary>
/// Stub <see cref="IIconResolverService"/>: walks the providers in DI registration order and returns
/// the first non-<c>null</c> answer.
/// </summary>
/// <remarks>
/// TODO: replace registration order with the stored priority ladder (keyed by
/// <see cref="IIconProvider.Name"/>), and cache resolved keys once the ladder can change at runtime.
/// </remarks>
public sealed class IconResolverService(IEnumerable<IIconProvider> providers) : IIconResolverService
{
    private readonly IIconProvider[] _providers = [.. providers];

    /// <inheritdoc />
    public HtmlString Resolve(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return HtmlString.Empty;

        foreach (var provider in _providers)
        {
            var markup = provider.ResolveIcon(key);
            if (markup is not null)
                return markup;
        }

        return HtmlString.Empty;
    }
}
