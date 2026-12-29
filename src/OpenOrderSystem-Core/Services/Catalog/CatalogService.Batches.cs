using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Data.DataModels.V2.Interfaces.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Batches;
using OpenOrderSystem.Core.Services.Catalog.Dto;
using OpenOrderSystem.Core.Services.Catalog.Tags;
using EntryType = OpenOrderSystem.Core.Services.Catalog.Batches.CatalogBatchEntryType;

namespace OpenOrderSystem.Core.Services.Catalog;

public partial class CatalogService
{
    public Task<CatalogBatchResult> ApplyBatch(CatalogBatch batch) => RunBatchAsync(batch, undoing: false, save: true);

    public Task<CatalogBatchResult> CheckBatch(CatalogBatch batch) => RunBatchAsync(batch, undoing: false, save: false);

    public Task<CatalogBatchResult> UndoBatch(CatalogBatch undo) => RunBatchAsync(undo, undoing: true, save: true);

    public async Task<IReadOnlyDictionary<Guid, string>> GetBatchNames(CatalogBatch batch)
    {
        var adds = (batch.Add ?? []).Where(e => e is not null).ToList();
        var entries = (batch.Update ?? []).Concat(batch.Remove ?? []).Concat(adds)
            .Concat(adds.SelectMany(a => (a.Variants ?? []).Concat(a.Options ?? []))).Where(e => e is not null);
        // IDs are unique across types, so there's no need to work out which type each one belongs to.
        var ids = entries.SelectMany(e => new[] { e.Id, e.ProductId, e.OptionId }.OfType<Guid>()
                .Concat((e.Values ?? []).Values.Where(c => c is not null).SelectMany(c => new[] { c.Previous, c.New })
                    .Where(v => v.ValueKind == JsonValueKind.String && v.TryGetGuid(out _)).Select(v => v.GetGuid())))
            .Distinct().ToList();

        await using var ctx = await _contextFactory.CreateDbContextAsync();
        var names = new Dictionary<Guid, string>();
        void Include(Dictionary<Guid, string> found)
        {
            foreach (var (id, name) in found) names[id] = name;
        }

        Include(await ctx.Products.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name));
        Include(await ctx.Variants.Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.Name, Product = x.Product!.Name })
            .ToDictionaryAsync(x => x.Id, x => $"{x.Product} ({x.Name})"));
        Include(await ctx.VariantGroups.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name));
        Include(await ctx.Options.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name));
        Include(await ctx.OptionGroups.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name));
        Include(await ctx.ProductGroups.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name));
        Include(await ctx.Media.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name));
        Include(await ctx.MediaGroups.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name));
        return names;
    }

    private async Task<CatalogBatchResult> RunBatchAsync(CatalogBatch batch, bool undoing, bool save)
    {
        try
        {
            await using var ctx = await _contextFactory.CreateDbContextAsync();
            // Serializable, so nothing can change between comparing the previous values and saving the new ones.
            // Anything that returns before the commit rolls everything back.
            await using var transaction = await ctx.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var result = await RunBatchAsync(ctx, batch, undoing);
            if (!result.IsSuccess) return result;
            if (!save) return new CatalogBatchResult();

            await transaction.CommitAsync();
            return result;
        }
        catch (Exception ex) { return FailBatch(CatalogResultStatus.StorageError, ex.Message); }
    }

    /// <summary>Validates and runs a batch in the caller's transaction, which the caller only commits on success.</summary>
    private async Task<CatalogBatchResult> RunBatchAsync(OosDbContext ctx, CatalogBatch batch, bool undoing)
    {
        if (CatalogBatchValidator.Validate(batch, _tags, undoing) is { Count: > 0 } invalid)
            return new CatalogBatchResult { Status = CatalogResultStatus.ValidationError, Message = "The batch isn't valid.", Problems = invalid };

        var run = new BatchRun(this, ctx, batch, undoing);
        await run.ApplyAsync();
        return run.Problems.Count > 0
            ? new CatalogBatchResult { Status = CatalogResultStatus.Conflict, Message = "The batch doesn't match the catalog.", Problems = run.Problems }
            : new CatalogBatchResult { Skipped = run.Skipped, Undo = undoing ? null : run.BuildUndo(), AddedIds = run.Ids };
    }

    /// <summary>
    /// Applies one valid batch in the caller's transaction. A normal run collects every problem and the caller rolls
    /// back; an undo skips what it can't do and carries on.
    /// </summary>
    private sealed class BatchRun(CatalogService service, OosDbContext ctx, CatalogBatch batch, bool undoing)
    {
        private sealed record TagChange(ICatalogEntry Item, string Key, JsonElement New, string Path);
        private sealed record SkuChange(Variant Variant, string? Sku, string Path);

        // One time for the whole run, so a status can't end halfway through it.
        private readonly DateTimeOffset _now = DateTimeOffset.UtcNow;

        private Dictionary<Guid, ProductGroup> _categories = [];
        private Dictionary<Guid, Product> _products = [];
        private Dictionary<Guid, Variant> _variants = [];
        private Dictionary<Guid, Option> _options = [];
        private Dictionary<Guid, OptionGroup> _optionGroups = [];
        private Dictionary<(Guid Product, Guid Option), ProductOption> _links = [];
        private readonly Dictionary<(EntryType, string Field), HashSet<Guid>> _references = [];

        private readonly List<TagChange> _tagChanges = [];
        private readonly List<SkuChange> _skuChanges = [];

        // Entries whose place in the catalog has to be checked once everything has moved.
        private readonly Dictionary<ProductGroup, string> _placedCategories = [];
        private readonly Dictionary<Product, string> _placedProducts = [];
        private readonly List<(Guid ProductId, string Path)> _editedProducts = [];
        private readonly Dictionary<ProductGroup, string> _archivedCategories = [];
        private readonly Dictionary<OptionGroup, string> _removedOptionGroups = [];

        private readonly HashSet<Guid> _snapshotProducts = [];
        private readonly HashSet<Guid> _changedOptions = [];

        private readonly List<CatalogBatchEntry> _undoUpdates = [], _undoAdds = [], _undoRemoves = [];

        public Dictionary<string, Guid> Ids { get; } = new(StringComparer.Ordinal);
        public List<CatalogBatchProblem> Problems { get; } = [];
        public List<CatalogBatchProblem> Skipped { get; } = [];

        private IEnumerable<CatalogBatchEntry> Updates => batch.Update ?? [];
        private IEnumerable<CatalogBatchEntry> Adds => batch.Add ?? [];
        private IEnumerable<CatalogBatchEntry> Removes => batch.Remove ?? [];

        public async Task ApplyAsync()
        {
            await LoadAsync();

            foreach (var (i, entry) in Adds.Index()) Add(entry, $"add[{i}]");
            foreach (var (i, entry) in Updates.Index()) Update(entry, $"update[{i}]");
            CheckPlacement();
            foreach (var (i, entry) in Removes.Index()) Remove(entry, $"remove[{i}]");
            await CheckArchivedCategoriesAsync();
            await RemoveOptionGroupsAsync();
            await CheckSkusAsync();
            if (Problems.Count > 0) return;
            await SaveAsync();

            // Tags can list things this batch added, which have to be saved before they can be found.
            await ApplyTagsAsync();
            if (Problems.Count > 0) return;
            await ctx.SaveChangesAsync();

            var optionIds = _changedOptions.ToList();
            if (optionIds.Count > 0)
                _snapshotProducts.UnionWith(await ctx.ProductOptions.Where(l => optionIds.Contains(l.OptionId)).Select(l => l.ProductId).ToListAsync());
            // Snapshots are taken from what was really stored.
            ctx.ChangeTracker.Clear();
            await service.SnapshotAffectedProductsAsync(ctx, _snapshotProducts);
            await ctx.SaveChangesAsync();
        }

        // ---- Loading ----

        private async Task LoadAsync()
        {
            foreach (var entry in Adds.Concat(Adds.SelectMany(a => a.Variants ?? [])).Where(e => e.Key is not null))
                Ids[entry.Key!] = Guid.NewGuid();

            var all = Updates.Concat(Removes).Concat(Adds).Concat(Adds.SelectMany(a => (a.Variants ?? []).Concat(a.Options ?? []))).ToList();
            List<Guid> Targets(EntryType type) => Updates.Concat(Removes).Where(e => e.Type == type).Select(e => e.Id!.Value).ToList();

            _categories = await ctx.ProductGroups.ToDictionaryAsync(g => g.Id);

            var variantIds = Targets(EntryType.Variant);
            _variants = await ctx.Variants.Where(v => variantIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id);

            var productIds = Targets(EntryType.Product).Concat(all.Where(e => e.ProductId is not null).Select(e => e.ProductId!.Value))
                .Concat(_variants.Values.Select(v => v.ProductId)).Distinct().ToList();
            _products = await ctx.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);

            var linkedOptionIds = all.Where(e => e.OptionId is not null).Select(e => e.OptionId!.Value).Distinct().ToList();
            var optionIds = Targets(EntryType.Option).Concat(linkedOptionIds).Distinct().ToList();
            _options = await ctx.Options.Where(o => optionIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id);

            var optionGroupIds = Targets(EntryType.OptionGroup);
            _optionGroups = await ctx.OptionGroups.Where(g => optionGroupIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id);

            var linkedProductIds = all.Where(e => e is { ProductId: not null, OptionId: not null }).Select(e => e.ProductId!.Value).Distinct().ToList();
            _links = await ctx.ProductOptions.Where(l => linkedProductIds.Contains(l.ProductId) && linkedOptionIds.Contains(l.OptionId))
                .ToDictionaryAsync(l => (l.ProductId, l.OptionId));

            await LoadReferencesAsync(EntryType.Product, "CoverMediaId", ctx.Media.Select(m => m.Id));
            await LoadReferencesAsync(EntryType.Product, "AlbumId", ctx.MediaGroups.Select(g => g.Id));
            await LoadReferencesAsync(EntryType.Variant, "GroupId", ctx.VariantGroups.Select(g => g.Id));
            await LoadReferencesAsync(EntryType.Option, "GroupId", ctx.OptionGroups.Select(g => g.Id));
            return;

            async Task LoadReferencesAsync(EntryType type, string field, IQueryable<Guid> existing)
            {
                var ids = all.Where(e => (e.Type ?? EntryType.Variant) == type && e.Values?.ContainsKey(field) == true)
                    .Select(e => e.Values![field].New).Where(v => v.ValueKind != JsonValueKind.Null).Select(v => v.GetGuid()).Distinct().ToList();
                _references[(type, field)] = ids.Count == 0 ? [] : (await existing.Where(id => ids.Contains(id)).ToListAsync()).ToHashSet();
            }
        }

        // ---- Adds ----

        private void Add(CatalogBatchEntry entry, string path)
        {
            var id = entry.Key is null ? Guid.NewGuid() : Ids[entry.Key];
            switch (entry.Type)
            {
                case EntryType.Category:
                    var category = new ProductGroup { Id = id };
                    ctx.ProductGroups.Add(category);
                    _categories[id] = category;
                    SetNew(category, entry, EntryType.Category, path);
                    _placedCategories[category] = path;
                    break;

                case EntryType.OptionGroup:
                    var optionGroup = new OptionGroup { Id = id };
                    ctx.OptionGroups.Add(optionGroup);
                    foreach (var (name, change) in entry.Values ?? [])
                        CatalogBatchFields.Set(optionGroup, name, CatalogBatchFields.Read(CatalogBatchFields.For(EntryType.OptionGroup)[name].Kind, change.New));
                    break;

                case EntryType.Option:
                    var option = new Option { Id = id };
                    ctx.Options.Add(option);
                    _options[id] = option;
                    SetNew(option, entry, EntryType.Option, path);
                    break;

                case EntryType.Product:
                    var product = new Product { Id = id };
                    ctx.Products.Add(product);
                    _products[id] = product;
                    SetNew(product, entry, EntryType.Product, path);
                    _placedProducts[product] = path;
                    _snapshotProducts.Add(id);
                    foreach (var (i, variant) in (entry.Variants ?? []).Index()) AddVariant(variant, id, $"{path}.variants[{i}]");
                    // Its options may come later in the batch, so links are added by key without looking them up.
                    foreach (var (i, link) in (entry.Options ?? []).Index()) AddLink(link, id, $"{path}.options[{i}]");
                    break;

                case EntryType.Variant:
                    var productId = Resolve(entry.ProductId, entry, CatalogBatchRelations.ProductKey);
                    var added = AddVariant(entry, productId, path);
                    _editedProducts.Add((productId, path));
                    _undoRemoves.Add(new CatalogBatchEntry { Type = EntryType.Variant, Id = added.Id });
                    return;

                case EntryType.ProductOption:
                    var linkedId = Resolve(entry.ProductId, entry, CatalogBatchRelations.ProductKey);
                    if (AddLink(entry, linkedId, path) is not { } newLink) return;
                    _editedProducts.Add((linkedId, path));
                    _undoRemoves.Add(new CatalogBatchEntry { Type = EntryType.ProductOption, ProductId = newLink.ProductId, OptionId = newLink.OptionId });
                    return;
            }
            _undoRemoves.Add(new CatalogBatchEntry { Type = entry.Type, Id = id });
        }

        private Variant AddVariant(CatalogBatchEntry entry, Guid productId, string path)
        {
            var variant = new Variant { Id = entry.Key is null ? Guid.NewGuid() : Ids[entry.Key], ProductId = productId };
            ctx.Variants.Add(variant);
            SetNew(variant, entry, EntryType.Variant, path);
            _snapshotProducts.Add(productId);
            return variant;
        }

        private ProductOption? AddLink(CatalogBatchEntry entry, Guid productId, string path)
        {
            var optionId = Resolve(entry.OptionId, entry, CatalogBatchRelations.OptionKey);
            if (entry.OptionId is not null)
            {
                if (!_options.TryGetValue(optionId, out var option)) return Fail("The option doesn't exist.");
                if (option.ArchivedUtc is not null && !undoing && !IsRestored(EntryType.Option, optionId)) return Fail($"The option '{option.Name}' is in the trash.");
            }
            if (undoing && !_products.ContainsKey(productId)) return Fail("The product doesn't exist.");
            if (_links.ContainsKey((productId, optionId))) return Fail("The product already has this option.");

            var link = new ProductOption { ProductId = productId, OptionId = optionId };
            ctx.ProductOptions.Add(link);
            _links[(productId, optionId)] = link;
            foreach (var (name, change) in entry.Values ?? [])
                CatalogBatchFields.Set(link, name, CatalogBatchFields.Read(CatalogBatchFields.For(EntryType.ProductOption)[name].Kind, change.New));
            _snapshotProducts.Add(productId);
            return link;

            ProductOption? Fail(string message)
            {
                Problem(path, message);
                return null;
            }
        }

        private void SetNew(ICatalogEntry entity, CatalogBatchEntry entry, EntryType type, string path)
        {
            foreach (var (name, change) in entry.Values ?? [])
            {
                var value = CatalogBatchFields.Read(CatalogBatchFields.For(type)[name].Kind, change.New);
                if (!CheckReference(type, name, value, $"{path}.values.{name}")) continue;
                if (entity is Variant variant && name == "Sku") _skuChanges.Add(new(variant, (string?)value, $"{path}.values.Sku"));
                else CatalogBatchFields.Set(entity, name, value);
            }
            foreach (var (name, key) in entry.Relations ?? [])
                if (FieldOf(name) is { } field) CatalogBatchFields.Set(entity, field, Ids[key]);
            foreach (var (name, change) in entry.Status ?? [])
                SetStatus(entity, Enum.Parse<CatalogStatus>(name), ReadStatus(change.New));
            foreach (var (key, change) in entry.Metadata ?? [])
                SetMetadata(entity, key, change.New);
            foreach (var (key, change) in entry.Tags ?? [])
                _tagChanges.Add(new(entity, key, change.New, $"{path}.tags.{key}"));
        }

        // ---- Updates ----

        private void Update(CatalogBatchEntry entry, string path)
        {
            var type = entry.Type!.Value;
            var undo = new CatalogBatchEntry
            {
                Type = type, Id = entry.Id, ProductId = entry.ProductId, OptionId = entry.OptionId, Values = [], Status = [], Tags = [], Metadata = []
            };
            var changesContent = entry.Values is { Count: > 0 } || entry.Relations is { Count: > 0 } || entry.Metadata is { Count: > 0 };

            if (type == EntryType.ProductOption)
            {
                if (!_links.TryGetValue((entry.ProductId!.Value, entry.OptionId!.Value), out var link))
                {
                    Problem(path, "The product doesn't have this option.");
                    return;
                }
                UpdateValues(link, entry, type, undo, path);
                _editedProducts.Add((link.ProductId, path));
                _snapshotProducts.Add(link.ProductId);
                Record(undo);
                return;
            }

            if (type == EntryType.OptionGroup)
            {
                if (!_optionGroups.TryGetValue(entry.Id!.Value, out var optionGroup))
                {
                    Problem(path, "This doesn't exist.");
                    return;
                }
                UpdateValues(optionGroup, entry, type, undo, path);
                Record(undo);
                return;
            }

            if (Find(type, entry.Id!.Value) is not { } entity)
            {
                Problem(path, "This doesn't exist.");
                return;
            }

            // An undo still puts values back on something in the trash, or it could be restored later with a sale price.
            var archive = entry.Values?.GetValueOrDefault(CatalogBatchFields.IsArchived);
            if (entity.ArchivedUtc is not null && archive is null && !undoing)
            {
                Problem(path, "This is in the trash.");
                return;
            }
            if (archive is not null) UpdateArchived(entity, archive, entry, undo, path);

            UpdateValues(entity, entry, type, undo, path);
            foreach (var (name, key) in entry.Relations ?? [])
            {
                var field = FieldOf(name)!;
                RecordValue(undo, field, CatalogBatchFields.Get(entity, field), Ids[key]);
                CatalogBatchFields.Set(entity, field, Ids[key]);
            }
            UpdateStatuses(entity, entry, undo, path);
            UpdateMetadata(entity, entry, undo, path);
            UpdateTags(entity, entry, undo, path);
            Record(undo);

            switch (entity)
            {
                case ProductGroup category: _placedCategories[category] = path; break;
                case Product product:
                    _placedProducts[product] = path;
                    if (changesContent) _snapshotProducts.Add(product.Id);
                    break;
                case Variant variant:
                    _editedProducts.Add((variant.ProductId, path));
                    if (changesContent) _snapshotProducts.Add(variant.ProductId);
                    break;
                case Option option when changesContent: _changedOptions.Add(option.Id); break;
            }
        }

        private void UpdateArchived(ICatalogEntry entity, CatalogBatchChange change, CatalogBatchEntry entry, CatalogBatchEntry undo, string path)
        {
            var archived = entity.ArchivedUtc is not null;
            if (archived != change.Previous.GetBoolean())
            {
                Problem($"{path}.values.{CatalogBatchFields.IsArchived}", archived ? "This is in the trash." : "This isn't in the trash.");
                return;
            }
            var archive = change.New.GetBoolean();
            if (archive == archived) return;

            undo.Values![CatalogBatchFields.IsArchived] = Change(archive, archived);
            if (archive)
            {
                Archive(entity, path);
                return;
            }
            var hidden = GetStatus(entity, CatalogStatus.Hidden);
            SetArchived(entity, archived: false);
            // Restoring hides it. When the entry says what Hidden should be, that has to be compared with what it was.
            if (entry.Status?.ContainsKey(nameof(CatalogStatus.Hidden)) == true) entity.HiddenUntilUtc = hidden;
            else RecordStatus(undo, CatalogStatus.Hidden, hidden, ICatalogEntry.Permanent);
        }

        private void UpdateValues(object entity, CatalogBatchEntry entry, EntryType type, CatalogBatchEntry undo, string path)
        {
            foreach (var (name, change) in entry.Values ?? [])
            {
                if (name == CatalogBatchFields.IsArchived) continue;
                var at = $"{path}.values.{name}";
                var kind = CatalogBatchFields.For(type)[name].Kind;
                var live = CatalogBatchFields.Get(entity, name);
                if (!Equals(live, Blank(CatalogBatchFields.Read(kind, change.Previous))))
                {
                    Mismatch(at, CatalogBatchFields.Write(live), change.Previous);
                    continue;
                }
                var value = CatalogBatchFields.Read(kind, change.New);
                if (!CheckReference(type, name, value, at)) continue;

                RecordValue(undo, name, live, Blank(value));
                if (entity is Variant variant && name == "Sku") _skuChanges.Add(new(variant, (string?)value, at));
                else CatalogBatchFields.Set(entity, name, value);
            }

            // A group's blank description reads as none.
            object? Blank(object? value) => entity is ProductGroup or OptionGroup && value is "" ? null : value;
        }

        private void UpdateStatuses(ICatalogEntry entity, CatalogBatchEntry entry, CatalogBatchEntry undo, string path)
        {
            foreach (var (name, change) in entry.Status ?? [])
            {
                var status = Enum.Parse<CatalogStatus>(name);
                var live = GetStatus(entity, status);
                if (!CatalogBatchValues.SameStatus(live, ReadStatus(change.Previous)))
                {
                    Mismatch($"{path}.status.{name}", CatalogBatchValues.WriteStatus(live), change.Previous);
                    continue;
                }
                var until = ReadStatus(change.New);
                RecordStatus(undo, status, live, until);
                SetStatus(entity, status, until);
            }
        }

        private void UpdateMetadata(ICatalogEntry entity, CatalogBatchEntry entry, CatalogBatchEntry undo, string path)
        {
            foreach (var (key, change) in entry.Metadata ?? [])
            {
                var live = Metadata(entity).TryGetValue(key, out var value) ? value : CatalogBatchFields.Write(null);
                if (!JsonElement.DeepEquals(live, change.Previous))
                {
                    Mismatch($"{path}.metadata.{key}", live, change.Previous);
                    continue;
                }
                if (JsonElement.DeepEquals(live, change.New)) continue;
                undo.Metadata![key] = new CatalogBatchChange { Previous = change.New, New = live };
                SetMetadata(entity, key, change.New);
            }
        }

        private void UpdateTags(ICatalogEntry entity, CatalogBatchEntry entry, CatalogBatchEntry undo, string path)
        {
            foreach (var (key, change) in entry.Tags ?? [])
            {
                var at = $"{path}.tags.{key}";
                var tag = Tags(entity).FirstOrDefault(t => t.Key == key);
                var live = CatalogBatchValues.WriteTag(tag is not null, CatalogTagValues.Parse(tag?.ValueJson));
                if (!SameTag(key, live, change.Previous))
                {
                    Mismatch(at, live, change.Previous);
                    continue;
                }
                var value = ResolveTag(change.New);
                if (SameTag(key, live, value)) continue;
                undo.Tags![key] = new CatalogBatchChange { Previous = value, New = live };
                _tagChanges.Add(new(entity, key, change.New, at));
            }
        }

        /// <summary>Compares tags as they'd be stored, so the way an item list is written makes no difference.</summary>
        private bool SameTag(string key, JsonElement a, JsonElement b)
        {
            CatalogBatchValues.TryReadTag(a, out var hasA, out var valueA);
            CatalogBatchValues.TryReadTag(b, out var hasB, out var valueB);
            if (hasA != hasB || CatalogTagValues.HasValue(valueA) != CatalogTagValues.HasValue(valueB)) return false;
            if (!CatalogTagValues.HasValue(valueA)) return true;
            if (service._tags.TryGet(key, out var declared) && declared.ValueType == CatalogTagValueType.Items
                && CatalogTagValues.ToItems(valueA!.Value) is { } itemsA && CatalogTagValues.ToItems(valueB!.Value) is { } itemsB)
                return itemsA.SequenceEqual(itemsB);
            return JsonElement.DeepEquals(valueA!.Value, valueB!.Value);
        }

        // ---- Removes ----

        private void Remove(CatalogBatchEntry entry, string path)
        {
            if (entry.Type == EntryType.ProductOption)
            {
                if (!_links.Remove((entry.ProductId!.Value, entry.OptionId!.Value), out var link))
                {
                    // An undo wanted it gone anyway.
                    if (!undoing) Problem(path, "The product doesn't have this option.");
                    return;
                }
                ctx.ProductOptions.Remove(link);
                _snapshotProducts.Add(link.ProductId);
                _undoAdds.Add(new CatalogBatchEntry
                {
                    Type = EntryType.ProductOption, ProductId = link.ProductId, OptionId = link.OptionId,
                    Values = CatalogBatchFields.For(EntryType.ProductOption).Keys
                        .ToDictionary(f => f, f => new CatalogBatchChange { New = CatalogBatchFields.Write(CatalogBatchFields.Get(link, f)) })
                });
                return;
            }

            if (entry.Type == EntryType.OptionGroup)
            {
                // Only an undo gets here. If the group is gone already, that's what it wanted.
                if (_optionGroups.TryGetValue(entry.Id!.Value, out var optionGroup)) _removedOptionGroups[optionGroup] = path;
                return;
            }

            if (Find(entry.Type!.Value, entry.Id!.Value) is not { } entity)
            {
                Problem(path, "This doesn't exist.");
                return;
            }
            if (entity.ArchivedUtc is not null)
            {
                if (!undoing) Problem(path, "This is already in the trash.");
                return;
            }

            // Naming the hidden status, even unchanged, brings it back the way it was instead of hidden.
            var hidden = CatalogBatchValues.WriteStatus(GetStatus(entity, CatalogStatus.Hidden));
            _undoUpdates.Add(new CatalogBatchEntry
            {
                Type = entry.Type, Id = entry.Id,
                Values = new() { [CatalogBatchFields.IsArchived] = Change(previous: true, @new: false) },
                Status = new() { [nameof(CatalogStatus.Hidden)] = new CatalogBatchChange { Previous = hidden, New = hidden } }
            });
            Archive(entity, path);
        }

        private void Archive(ICatalogEntry entity, string path)
        {
            SetArchived(entity, archived: true);
            switch (entity)
            {
                case ProductGroup category: _archivedCategories[category] = path; break;
                case Variant variant: _snapshotProducts.Add(variant.ProductId); break;
                case Option option: _changedOptions.Add(option.Id); break;
            }
        }

        // ---- Checks on the result ----

        /// <summary>Checks where things ended up, now that everything else in the batch has moved too.</summary>
        private void CheckPlacement()
        {
            // An undo puts a category back where it was when it can't go, which can affect the ones checked before it.
            bool again;
            do
            {
                again = false;
                foreach (var (category, path) in _placedCategories.Where(c => c.Key.ArchivedUtc is null).ToList())
                {
                    if (PlacementProblem(category.ParentId, category.Id) is not { } problem) continue;
                    Problem(path, problem);
                    _placedCategories.Remove(category);
                    if (undoing) again |= PutBack(category, nameof(ProductGroup.ParentId), category.Id);
                }
            } while (again);

            foreach (var (product, path) in _placedProducts.Where(p => p.Key.ArchivedUtc is null))
                if (PlacementProblem(product.GroupId, null) is { } problem)
                {
                    Problem(path, problem);
                    if (undoing) PutBack(product, nameof(Product.GroupId), null);
                }

            if (undoing) return;
            foreach (var (productId, path) in _editedProducts)
                if (!_products.TryGetValue(productId, out var product)) Problem(path, "The product doesn't exist.");
                else if (product.ArchivedUtc is not null) Problem(path, $"The product '{product.Name}' is in the trash.");
        }

        /// <param name="id">The category being placed, to find loops. Null for a product.</param>
        private string? PlacementProblem(Guid? categoryId, Guid? id)
        {
            if (categoryId is not { } parentId) return null;
            if (!_categories.TryGetValue(parentId, out var parent)) return "Its category doesn't exist.";
            if (parent.ArchivedUtc is not null) return $"Its category '{parent.Name}' is in the trash.";
            if (id is null) return null;

            var visited = new HashSet<Guid>();
            for (var current = parent; current is not null && visited.Add(current.Id);
                 current = current.ParentId is { } next ? _categories.GetValueOrDefault(next) : null)
                if (current.Id == id) return "A category can't be inside itself.";
            return null;
        }

        /// <summary>Puts something back in its old category, or takes back the whole change if that one is gone too.</summary>
        private bool PutBack(ICatalogEntry entity, string field, Guid? id)
        {
            var entry = ctx.Entry(entity);
            entry.Property(field).CurrentValue = entry.Property(field).OriginalValue;
            if (PlacementProblem((Guid?)entry.Property(field).CurrentValue, id) is not null)
            {
                entry.CurrentValues.SetValues(entry.OriginalValues);
                _tagChanges.RemoveAll(t => t.Item == entity);
            }
            return true;
        }

        /// <summary>A category can only be archived once nothing active is left in it.</summary>
        private async Task CheckArchivedCategoriesAsync()
        {
            if (_archivedCategories.Count == 0) return;
            var ids = _archivedCategories.Keys.Select(c => c.Id).ToList();
            var stored = await ctx.Products.AsNoTracking().IgnoreAutoIncludes()
                .Where(p => p.GroupId != null && ids.Contains(p.GroupId.Value) && p.ArchivedUtc == null)
                .Select(p => new { p.Id, p.GroupId }).ToListAsync();
            var inUse = stored.Where(p => !_products.ContainsKey(p.Id)).Select(p => p.GroupId!.Value)
                .Concat(_products.Values.Where(p => p is { ArchivedUtc: null, GroupId: not null }).Select(p => p.GroupId!.Value)).ToHashSet();

            // Keeping one category can mean its parent isn't empty either.
            bool again;
            do
            {
                again = false;
                foreach (var (category, path) in _archivedCategories.ToList())
                {
                    if (!inUse.Contains(category.Id) && !_categories.Values.Any(c => c.ArchivedUtc is null && c.ParentId == category.Id)) continue;
                    Problem(path, $"'{category.Name}' still has products or categories in it.");
                    _archivedCategories.Remove(category);
                    if (!undoing) continue;
                    category.ArchivedUtc = null;
                    again = true;
                }
            } while (again);
        }

        /// <summary>
        /// Deletes the option groups an undo takes back, except those that have been put to other use since. Options in
        /// the trash don't keep a group, but have to let go of it.
        /// </summary>
        private async Task RemoveOptionGroupsAsync()
        {
            foreach (var (group, path) in _removedOptionGroups)
            {
                // Options this undo has moved are tracked, so they come back with the group they have now.
                var members = (await ctx.Options.Where(o => o.GroupId == group.Id).ToListAsync())
                    .Concat(_options.Values).Distinct().Where(o => o.GroupId == group.Id).ToList();
                if (members.Any(o => o.ArchivedUtc is null) || await ctx.OptionGroups.AnyAsync(g => g.ParentId == group.Id))
                {
                    Problem(path, $"'{group.Name}' still has options or groups in it.");
                    continue;
                }
                foreach (var option in members)
                {
                    option.GroupId = null;
                    _changedOptions.Add(option.Id);
                }
                ctx.OptionGroups.Remove(group);
            }
        }

        /// <summary>Checks that every new SKU is free, or is being given up by another variant in the batch.</summary>
        private async Task CheckSkusAsync()
        {
            var skus = _skuChanges.Where(c => c.Sku is not null).Select(c => c.Sku!).Distinct().ToList();
            if (skus.Count == 0) return;
            var holders = await ctx.Variants.AsNoTracking().IgnoreAutoIncludes().Where(v => v.Sku != null && skus.Contains(v.Sku))
                .Select(v => new { v.Id, v.Sku, Archived = v.ArchivedUtc != null || v.Product!.ArchivedUtc != null }).ToListAsync();

            // Skipping one change in an undo can leave a SKU in use that another change needed.
            bool again;
            do
            {
                again = false;
                foreach (var change in _skuChanges.ToList())
                {
                    var holder = holders.FirstOrDefault(h => h.Sku == change.Sku && h.Id != change.Variant.Id);
                    if (holder is null || _skuChanges.Any(c => c.Variant.Id == holder.Id)) continue;
                    Problem(change.Path, holder.Archived
                        ? $"The SKU '{change.Sku}' is used by an item in the trash. Restore that item, or use a different SKU."
                        : $"The SKU '{change.Sku}' is already used by another variant.");
                    _skuChanges.Remove(change);
                    again = true;
                }
            } while (again);
        }

        // ---- Saving ----

        private async Task SaveAsync()
        {
            // Two variants can trade SKUs, which the unique index only allows if both let go first.
            var given = _skuChanges.Where(c => c.Sku is not null).Select(c => c.Sku!).ToHashSet(StringComparer.Ordinal);
            if (_skuChanges.Any(c => c.Variant.Sku is { } held && given.Contains(held)))
            {
                foreach (var change in _skuChanges) change.Variant.Sku = null;
                await ctx.SaveChangesAsync();
            }
            foreach (var change in _skuChanges) change.Variant.Sku = change.Sku;
            await ctx.SaveChangesAsync();
        }

        private async Task ApplyTagsAsync()
        {
            foreach (var change in _tagChanges)
            {
                CatalogBatchValues.TryReadTag(ResolveTag(change.New), out var exists, out var value);
                if (!exists)
                {
                    switch (change.Item)
                    {
                        case Product p: p.Tags.RemoveAll(t => t.Key == change.Key); break;
                        case Variant v: v.Tags.RemoveAll(t => t.Key == change.Key); break;
                        case Option o:  o.Tags.RemoveAll(t => t.Key == change.Key); break;
                    }
                    continue;
                }

                List<CatalogTagDto> tag = [new(change.Key, value)];
                var type = change.Item switch
                {
                    Product => CatalogItemType.Product,
                    Variant => CatalogItemType.Variant,
                    _       => CatalogItemType.Option
                };
                if (await service.ValidateTagsAsync(ctx, type, tag) is { } error)
                {
                    Problem(change.Path, error.Message ?? "This tag can't be set.");
                    continue;
                }
                switch (change.Item)
                {
                    case Product p: service.ApplyTags(p, tag); break;
                    case Variant v: service.ApplyTags(v, tag); break;
                    case Option o:  service.ApplyTags(o, tag); break;
                }
            }
        }

        // ---- Undo ----

        public CatalogBatch BuildUndo() => new()
        {
            Version = CatalogBatch.CurrentVersion,
            Created = _now,
            Update = _undoUpdates.Count > 0 ? _undoUpdates : null,
            Add = _undoAdds.Count > 0 ? _undoAdds : null,
            Remove = _undoRemoves.Count > 0 ? _undoRemoves : null
        };

        private void Record(CatalogBatchEntry undo)
        {
            if (undo.Values!.Count + undo.Status!.Count + undo.Tags!.Count + undo.Metadata!.Count == 0) return;
            _undoUpdates.Add(undo with { Values = NotEmpty(undo.Values), Status = NotEmpty(undo.Status), Tags = NotEmpty(undo.Tags), Metadata = NotEmpty(undo.Metadata) });

            static Dictionary<string, CatalogBatchChange>? NotEmpty(Dictionary<string, CatalogBatchChange> changes) => changes.Count > 0 ? changes : null;
        }

        private static void RecordValue(CatalogBatchEntry undo, string field, object? old, object? value)
        {
            if (!Equals(old, value)) undo.Values![field] = Change(value, old);
        }

        private static void RecordStatus(CatalogBatchEntry undo, CatalogStatus status, DateTimeOffset? old, DateTimeOffset? until)
        {
            if (!CatalogBatchValues.SameStatus(old, until))
                undo.Status![status.ToString()] = new CatalogBatchChange { Previous = CatalogBatchValues.WriteStatus(until), New = CatalogBatchValues.WriteStatus(old) };
        }

        private static CatalogBatchChange Change(object? previous, object? @new) =>
            new() { Previous = CatalogBatchFields.Write(previous), New = CatalogBatchFields.Write(@new) };

        // ---- Helpers ----

        private void Problem(string path, string message) => (undoing ? Skipped : Problems).Add(new(path, message));

        private void Mismatch(string path, JsonElement live, JsonElement expected) =>
            Problem(path, $"This is {live.GetRawText()} now, not {expected.GetRawText()}.");

        private bool CheckReference(EntryType type, string field, object? value, string path)
        {
            // Categories are checked once everything has moved.
            if (value is not Guid id || !_references.TryGetValue((type, field), out var existing) || existing.Contains(id)) return true;
            Problem(path, "What this points at doesn't exist.");
            return false;
        }

        private Guid Resolve(Guid? id, CatalogBatchEntry entry, string relation) => id ?? Ids[entry.Relations![relation]];

        private bool IsRestored(EntryType type, Guid id) =>
            Updates.Any(u => u.Type == type && u.Id == id && u.Values?.ContainsKey(CatalogBatchFields.IsArchived) == true);

        private ICatalogEntry? Find(EntryType type, Guid id) => type switch
        {
            EntryType.Product  => _products.GetValueOrDefault(id),
            EntryType.Variant  => _variants.GetValueOrDefault(id),
            EntryType.Option   => _options.GetValueOrDefault(id),
            EntryType.Category => _categories.GetValueOrDefault(id),
            _                  => null
        };

        /// <summary>The field a relation sets, or null if it isn't one.</summary>
        private static string? FieldOf(string relation) => relation switch
        {
            CatalogBatchRelations.GroupKey  => "GroupId",
            CatalogBatchRelations.ParentKey => "ParentId",
            _                               => null
        };

        /// <summary>Reads a status from the batch. One that has ended counts as not set.</summary>
        private DateTimeOffset? ReadStatus(JsonElement value)
        {
            CatalogBatchValues.TryReadStatus(value, out var until);
            return until > _now ? until : null;
        }

        private DateTimeOffset? GetStatus(ICatalogEntry entity, CatalogStatus status)
        {
            var until = status switch
            {
                CatalogStatus.Hidden       => entity.HiddenUntilUtc,
                CatalogStatus.InternalOnly => entity.InternalUntilUtc,
                _                          => (entity as ICatalogItem)?.OutOfStockUntilUtc
            };
            return until > _now ? until : null;
        }

        private static void SetStatus(ICatalogEntry entity, CatalogStatus status, DateTimeOffset? until)
        {
            switch (status)
            {
                case CatalogStatus.Hidden:       entity.HiddenUntilUtc = until; break;
                case CatalogStatus.InternalOnly: entity.InternalUntilUtc = until; break;
                default:                         ((ICatalogItem)entity).OutOfStockUntilUtc = until; break;
            }
        }

        private JsonElement ResolveTag(JsonElement tag)
        {
            CatalogBatchValues.TryReadTag(tag, out var exists, out var value);
            return CatalogBatchValues.WriteTag(exists, value is { } v ? CatalogBatchValues.ResolveItemKeys(v, Ids) : null);
        }

        private static IEnumerable<CatalogTag> Tags(ICatalogEntry entity) => entity switch
        {
            Product p => p.Tags,
            Variant v => v.Tags,
            Option o  => o.Tags,
            _         => []
        };

        private static IReadOnlyDictionary<string, JsonElement> Metadata(ICatalogEntry entity) => entity switch
        {
            Product p => p.Metadata,
            Variant v => v.Metadata,
            Option o  => o.Metadata,
            _         => new Dictionary<string, JsonElement>()
        };

        private static void SetMetadata(ICatalogEntry entity, string key, JsonElement value)
        {
            var change = new Dictionary<string, JsonElement> { [key] = value };
            switch (entity)
            {
                case Product p: ApplyMetadata(change, p.SetMetadata, p.RemoveMetadata); break;
                case Variant v: ApplyMetadata(change, v.SetMetadata, v.RemoveMetadata); break;
                case Option o:  ApplyMetadata(change, o.SetMetadata, o.RemoveMetadata); break;
            }
        }
    }
}
