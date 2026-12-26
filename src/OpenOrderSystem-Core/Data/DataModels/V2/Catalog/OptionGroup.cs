using System;
using OpenOrderSystem.Core.Data.DataModels.V2.Interfaces.Catalog;

namespace OpenOrderSystem.Core.Data.DataModels.V2.Catalog;

public class OptionGroup : IGroupable<OptionGroup, Option>
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public Guid? ParentId { get; set; }
    public OptionGroup? Parent { get; set; }
    public ICollection<OptionGroup>? Children { get; set; }
    public int SortPriority { get; set; }

    /// <summary>
    /// How many of this group's options can be on one item, or <see langword="null"/> for any number. Included options
    /// count, quantities don't, and neither do the options of child groups.
    /// </summary>
    public int? MaxSelections { get; set; }

    public ICollection<Option>? Members { get; set;}
}
