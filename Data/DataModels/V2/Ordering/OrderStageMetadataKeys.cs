namespace OpenOrderSystem.Core.Data.DataModels.V2.Ordering;

/// <summary>
/// Keys for <see cref="OrderStage.Metadata"/>. Every key a core feature reads goes here, so features don't collide
/// and a stage editor can list what a stage may carry.
/// </summary>
/// <remarks>Keys are <c>area:name</c>, like config keys. A missing key means the feature's default.</remarks>
public static class OrderStageMetadataKeys
{
    /// <summary>
    /// The stage's own color, as an OKLCH hue in degrees from 0 up to (not including) 360, stored as a JSON number.
    /// Stage views (the staff terminal, customer boards) use it unless their own settings override it. Read it
    /// with <c>StageHue.FromMetadata</c>, which ignores a value that isn't a valid hue.
    /// </summary>
    public const string Hue = "ui:hue";
}
