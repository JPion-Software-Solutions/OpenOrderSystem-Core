// OpenOrderSystem.Core/Services/UI/Theme/Icons/Interface/IIconResolverService.cs

using Microsoft.AspNetCore.Html;

namespace OpenOrderSystem.Core.Services.UI.Theme.Icons.Interface;

/// <summary>
/// Turns a semantic icon key into markup by asking the registered <see cref="IIconProvider"/>s
/// from the top of the priority ladder down. Views call this; they never talk to providers directly.
/// </summary>
public interface IIconResolverService
{
    /// <summary>
    /// Resolves the markup for an icon key.
    /// </summary>
    /// <param name="key">A key from <see cref="Icons.IconKeys"/>, or a namespaced plugin key (<c>pluginid:name</c>).</param>
    /// <returns>
    /// The first provider's non-<c>null</c> answer, or <see cref="HtmlString.Empty"/> when no provider
    /// supplies the key (or the key is blank). Never <c>null</c>, so views can render it directly.
    /// </returns>
    HtmlString Resolve(string? key);
}
