// OpenOrderSystem.Core/Services/UI/Help/Interfaces/IHelpService.cs

namespace OpenOrderSystem.Core.Services.UI.Help.Interfaces;

/// <summary>Help topics from every <see cref="IHelpProvider"/>, merged. Loaded once, on first use.</summary>
public interface IHelpService
{
    /// <summary>Whether a topic exists for <paramref name="key"/> in any language.</summary>
    bool HasTopic(string key);

    /// <summary>
    /// The topic for <paramref name="key"/> in the best available language, with additions from other sources, and
    /// the general help. The topic is <c>null</c> when there is none.
    /// </summary>
    /// <param name="key">The topic key.</param>
    /// <param name="language">
    /// The preferred language, such as <c>es-MX</c>. Falls back to the base language (<c>es</c>), then <c>en</c>.
    /// </param>
    HelpView GetView(string key, string? language);
}
