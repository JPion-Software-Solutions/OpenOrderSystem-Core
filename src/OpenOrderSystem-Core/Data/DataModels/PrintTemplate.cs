namespace OpenOrderSystem.Core.Data.DataModels
{
    /// <summary>
    /// Stored columns of a legacy print template. Nothing prints from it anymore; it only keeps
    /// <see cref="ApplicationDbContext"/> matching its migration snapshot. Delete it with the legacy context.
    /// </summary>
    public class PrintTemplate
    {
        public string Id { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// JSON array of the template's build steps, kept as stored.
        /// </summary>
        public string BuildInstructions { get; set; } = string.Empty;

        public bool DefaultOrderTemplate { get; set; } = false;

        public bool DefaultEndOfDayTemplate { get; set; } = false;
    }
}
