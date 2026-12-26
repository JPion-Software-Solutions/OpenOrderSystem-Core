using System.Text.Json;
using OpenOrderSystem.Core.Services.Catalog.Tags;
using EntryType = OpenOrderSystem.Core.Services.Catalog.Batches.CatalogBatchEntryType;

namespace OpenOrderSystem.Core.Services.Catalog.Batches;

/// <summary>
/// Finds everything wrong with a batch that can be found without looking at the catalog. Whether IDs exist, SKUs are
/// free and <c>previous</c> values still match can only be checked when it is applied.
/// </summary>
public static class CatalogBatchValidator
{
    /// <summary>Checks a batch.</summary>
    /// <param name="tags">The declared tags.</param>
    /// <returns>Every problem found. Empty if there are none.</returns>
    public static IReadOnlyList<CatalogBatchProblem> Validate(CatalogBatch batch, ICatalogTagRegistry tags) => Validate(batch, tags, undoing: false);

    /// <param name="undoing">
    /// Whether this is an undo batch. Those can archive in an update, put back values a normal batch couldn't set, and
    /// name tags that aren't declared anymore.
    /// </param>
    internal static IReadOnlyList<CatalogBatchProblem> Validate(CatalogBatch batch, ICatalogTagRegistry tags, bool undoing)
    {
        var run = new Run(tags, undoing);
        run.Check(batch);
        return run.Problems;
    }

    private enum Action { Update, Add, Remove }

    /// <summary>Something an entry points at: an ID, or the key of something this batch adds.</summary>
    private readonly record struct Target(Guid? Id, string? Key);

    private sealed class Run(ICatalogTagRegistry tags, bool undoing)
    {
        private readonly Dictionary<string, EntryType> _keys = new(StringComparer.Ordinal);
        private readonly HashSet<(EntryType, Guid)> _targets = [];
        private readonly HashSet<(Target Product, Target Option)> _links = [];
        private readonly HashSet<string> _skus = new(StringComparer.Ordinal);
        private Dictionary<string, Guid> _placeholderIds = [];

        public List<CatalogBatchProblem> Problems { get; } = [];

        public void Check(CatalogBatch batch)
        {
            if (batch.Version != CatalogBatch.CurrentVersion)
            {
                Problem("version", $"Version {batch.Version} isn't supported. Use version {CatalogBatch.CurrentVersion}.");
                return;
            }
            List<CatalogBatchEntry> update = batch.Update ?? [], add = batch.Add ?? [], remove = batch.Remove ?? [];
            if (update.Count + add.Count + remove.Count == 0 && !undoing)
                Problem("", "The batch doesn't change anything.");

            // Keys first, since an entry can refer to one that comes later.
            Each(add, "add", (entry, path) =>
            {
                AddKey(entry, entry.Type, path);
                Each(entry.Variants, $"{path}.variants", (variant, at) => AddKey(variant, EntryType.Variant, at));
            });
            _placeholderIds = _keys.Keys.ToDictionary(k => k, _ => Guid.NewGuid(), StringComparer.Ordinal);

            Each(update, "update", (entry, path) => CheckEntry(entry, path, Action.Update), report: true);
            Each(add, "add", (entry, path) => CheckEntry(entry, path, Action.Add), report: true);
            Each(remove, "remove", (entry, path) => CheckEntry(entry, path, Action.Remove), report: true);
            CheckParentLoops(add);
        }

        private void AddKey(CatalogBatchEntry entry, EntryType? type, string path)
        {
            if (entry.Key is null || type is null) return;
            if (string.IsNullOrWhiteSpace(entry.Key))
                Problem($"{path}.key", "A key can't be blank.");
            else if (type != EntryType.ProductOption && !_keys.TryAdd(entry.Key, type.Value))
                Problem($"{path}.key", $"The key '{entry.Key}' is used more than once.");
        }

        private void CheckEntry(CatalogBatchEntry entry, string path, Action action)
        {
            if (entry.Type is not { } type)
            {
                Problem($"{path}.type", "The type is required.");
                return;
            }

            if (action != Action.Add && entry.Key is not null)
                Problem($"{path}.key", "Only something being added can have a key.");
            CheckIdentity(entry, type, path, action);

            if (action == Action.Remove)
            {
                if (type == EntryType.OptionGroup && !undoing) Problem(path, "A batch can't remove an option group.");
                if (entry.Values is not null || entry.Relations is not null || entry.Status is not null || entry.Tags is not null
                    || entry.Metadata is not null || entry.Variants is not null || entry.Options is not null)
                    Problem(path, "A remove can't change anything else.");
                return;
            }

            if (type == EntryType.Product && action == Action.Add)
            {
                Each(entry.Variants, $"{path}.variants", (nested, at) => CheckNested(nested, at, EntryType.Variant), report: true);
                var options = new HashSet<Target>();
                Each(entry.Options, $"{path}.options", (nested, at) =>
                {
                    CheckNested(nested, at, EntryType.ProductOption);
                    if (OptionOf(nested) is { } option && !options.Add(option))
                        Problem(at, "This option is already on the product.");
                }, report: true);
            }
            else if (entry.Variants is not null || entry.Options is not null)
                Problem(path, "Only a new product can hold variants and options. Give them their own entries instead.");

            CheckChanges(entry, type, path, action);
        }

        private void CheckNested(CatalogBatchEntry entry, string path, EntryType type)
        {
            if (entry.Type is not null && entry.Type != type)
                Problem($"{path}.type", $"This has to be a {Name(type)}.");
            if (entry.ProductId is not null || Relation(entry, CatalogBatchRelations.ProductKey) is not null)
                Problem(path, "This already belongs to the product it's in, so it can't name one.");
            if (entry.Variants is not null || entry.Options is not null)
                Problem(path, "Only a new product can hold variants and options.");

            if (type == EntryType.ProductOption)
            {
                CheckLinkKey(entry, path);
                CheckReference(entry.OptionId, entry, CatalogBatchRelations.OptionKey, "optionId", path);
            }
            else if (entry.OptionId is not null)
                Problem($"{path}.optionId", "Only option links use this.");
            CheckChanges(entry, type, path, Action.Add);
        }

        /// <summary>Checks that the entry says what it's about, and that nothing else in the batch is about the same thing.</summary>
        private void CheckIdentity(CatalogBatchEntry entry, EntryType type, string path, Action action)
        {
            var isLink = type == EntryType.ProductOption;
            if (isLink)
            {
                CheckLinkKey(entry, path);
                if (action == Action.Add)
                {
                    CheckReference(entry.ProductId, entry, CatalogBatchRelations.ProductKey, "productId", path);
                    CheckReference(entry.OptionId, entry, CatalogBatchRelations.OptionKey, "optionId", path);
                }
                else
                {
                    if (IsMissing(entry.ProductId)) Problem($"{path}.productId", "The product is required.");
                    if (IsMissing(entry.OptionId)) Problem($"{path}.optionId", "The option is required.");
                    if (entry.Id is not null) Problem($"{path}.id", "Option links don't have an ID. Use productId and optionId.");
                }
                if (ProductOf(entry) is { } product && OptionOf(entry) is { } option && !_links.Add((product, option)))
                    Problem(path, "Another entry is already about this option link.");
                return;
            }

            if (entry.OptionId is not null) Problem($"{path}.optionId", "Only option links use this.");
            if (type == EntryType.Variant && action == Action.Add)
                CheckReference(entry.ProductId, entry, CatalogBatchRelations.ProductKey, "productId", path);
            else if (entry.ProductId is not null)
                Problem($"{path}.productId", "Only option links and new variants use this.");

            if (action == Action.Add) return;
            if (IsMissing(entry.Id)) Problem($"{path}.id", "The ID is required.");
            else if (!_targets.Add((type, entry.Id!.Value))) Problem(path, $"Another entry is already about this {Name(type)}.");
        }

        private void CheckLinkKey(CatalogBatchEntry entry, string path)
        {
            if (entry.Key is not null) Problem($"{path}.key", "Nothing can refer to an option link, so it can't have a key.");
        }

        /// <summary>Checks that exactly one of an ID and a key is given.</summary>
        private void CheckReference(Guid? id, CatalogBatchEntry entry, string relation, string idName, string path)
        {
            var hasKey = entry.Relations?.ContainsKey(relation) == true;
            if (id is not null && hasKey) Problem(path, $"Set either {idName} or {relation}, not both.");
            else if (IsMissing(id) && !hasKey) Problem(path, $"Either {idName} or {relation} is required.");
        }

        private void CheckChanges(CatalogBatchEntry entry, EntryType type, string path, Action action)
        {
            if (action == Action.Update && new[] { entry.Values, entry.Status, entry.Tags, entry.Metadata }.All(c => c is not { Count: > 0 })
                                        && entry.Relations is not { Count: > 0 })
                Problem(path, "This update doesn't change anything.");

            CheckRelations(entry, type, path, action);
            CheckValues(entry, type, path, action);
            CheckStatus(entry, type, path, action);
            CheckTags(entry, type, path, action);
            CheckMetadata(entry, type, path, action);
        }

        private void CheckRelations(CatalogBatchEntry entry, EntryType type, string path, Action action)
        {
            foreach (var (name, key) in entry.Relations ?? [])
            {
                var at = $"{path}.relations.{name}";
                (EntryType Target, string? Field)? relation = (name, type) switch
                {
                    (CatalogBatchRelations.GroupKey, EntryType.Product) => (EntryType.Category, "GroupId"),
                    (CatalogBatchRelations.GroupKey, EntryType.Option) => (EntryType.OptionGroup, "GroupId"),
                    (CatalogBatchRelations.ParentKey, EntryType.Category) => (EntryType.Category, "ParentId"),
                    (CatalogBatchRelations.ProductKey, EntryType.Variant or EntryType.ProductOption) when action == Action.Add => (EntryType.Product, null),
                    (CatalogBatchRelations.OptionKey, EntryType.ProductOption) when action == Action.Add => (EntryType.Option, null),
                    _ => null
                };
                if (relation is not { } allowed)
                {
                    Problem(at, $"{name} can't be used here.");
                    continue;
                }
                CheckKey(key, allowed.Target, at);
                if (allowed.Field is { } field && entry.Values?.ContainsKey(field) == true)
                    Problem(at, $"Set either {field} or {name}, not both.");
            }
        }

        private void CheckKey(string? key, EntryType expected, string path)
        {
            if (key is null || !_keys.TryGetValue(key, out var actual))
                Problem(path, $"Nothing in this batch is added with the key '{key}'.");
            else if (actual != expected)
                Problem(path, $"The key '{key}' is a {Name(actual)}, not a {Name(expected)}.");
        }

        private void CheckValues(CatalogBatchEntry entry, EntryType type, string path, Action action)
        {
            var fields = CatalogBatchFields.For(type);
            if (action == Action.Add)
                foreach (var (name, _) in fields.Where(f => f.Value.Required && entry.Values?.ContainsKey(f.Key) != true))
                    Problem($"{path}.values.{name}", $"A new {Name(type)} needs this.");

            Changes(entry.Values, $"{path}.values", action, (name, change, at) =>
            {
                if (!fields.TryGetValue(name, out var field))
                {
                    Problem(at, $"A {Name(type)} has no field called {name}.");
                    return;
                }
                if (action == Action.Update && CatalogBatchFields.CheckKind(field.Kind, change.Previous) is { } previousProblem)
                    Problem($"{at}.previous", previousProblem);
                if (CatalogBatchFields.CheckKind(field.Kind, change.New) is { } newProblem)
                    Problem($"{at}.new", newProblem);
                else if (change.New.ValueKind == JsonValueKind.Null)
                {
                    if (!field.Clearable) Problem($"{at}.new", "This can't be cleared.");
                }
                else CheckNewValue(entry, name, field, change, at, action);
            });
        }

        /// <summary>Checks a new value that has the right type and isn't null.</summary>
        private void CheckNewValue(CatalogBatchEntry entry, string name, CatalogBatchField field, CatalogBatchChange change, string at, Action action)
        {
            var value = change.New;
            switch (field.Kind)
            {
                case CatalogBatchFieldKind.Text:
                    var text = value.GetString()!;
                    if (!field.Clearable && string.IsNullOrWhiteSpace(text)) Problem($"{at}.new", "This can't be blank.");
                    if (text.Length > field.MaxLength) Problem($"{at}.new", $"This can't be longer than {field.MaxLength} characters.");
                    if (name == "Sku" && !_skus.Add(text)) Problem($"{at}.new", $"The SKU '{text}' is used more than once in this batch.");
                    break;
                case CatalogBatchFieldKind.Money when value.GetDecimal() < field.Min:
                case CatalogBatchFieldKind.Integer when value.GetInt32() < field.Min:
                    Problem($"{at}.new", $"This must be {field.Min} or more.");
                    break;
                // Prices are stored with two, and one that gets rounded when it's saved can't be undone later.
                case CatalogBatchFieldKind.Money when !undoing && decimal.Round(value.GetDecimal(), 2) != value.GetDecimal():
                    Problem($"{at}.new", "This can't have more than two decimals.");
                    break;
                case CatalogBatchFieldKind.Id when name == "ParentId" && action == Action.Update && value.GetGuid() == entry.Id:
                    Problem($"{at}.new", "A category can't be inside itself.");
                    break;
                case CatalogBatchFieldKind.Archived when action == Action.Add:
                    Problem(at, "Something new can't be archived or restored.");
                    break;
                case CatalogBatchFieldKind.Archived when value.GetBoolean() && !undoing:
                    Problem($"{at}.new", "This can only be set to false, to restore something. Use a remove to archive it.");
                    break;
                case CatalogBatchFieldKind.Archived when !value.GetBoolean() && change.Previous.ValueKind != JsonValueKind.True:
                    Problem($"{at}.previous", "Only something archived can be restored, so this must be true.");
                    break;
            }
        }

        private void CheckStatus(CatalogBatchEntry entry, EntryType type, string path, Action action)
        {
            if (entry.Status is not null && type is (EntryType.ProductOption or EntryType.OptionGroup))
            {
                Problem($"{path}.status", $"An {Name(type)} doesn't have statuses.");
                return;
            }
            Changes(entry.Status, $"{path}.status", action, (name, change, at) =>
            {
                if (!Enum.GetNames<CatalogStatus>().Contains(name)) Problem(at, $"There is no status called {name}.");
                else if (type == EntryType.Category && name == nameof(CatalogStatus.OutOfStock)) Problem(at, "A category can't be out of stock.");

                const string expected = "This must be null, \"permanent\", or a date and time with an offset, such as 2027-01-04T05:00:00Z.";
                if (action == Action.Update && !CatalogBatchValues.TryReadStatus(change.Previous, out _)) Problem($"{at}.previous", expected);
                if (!CatalogBatchValues.TryReadStatus(change.New, out _)) Problem($"{at}.new", expected);
            });
        }

        private void CheckTags(CatalogBatchEntry entry, EntryType type, string path, Action action)
        {
            CatalogItemType? itemType = type switch
            {
                EntryType.Product => CatalogItemType.Product,
                EntryType.Variant => CatalogItemType.Variant,
                EntryType.Option => CatalogItemType.Option,
                _ => null
            };
            if (entry.Tags is not null && itemType is null)
            {
                Problem($"{path}.tags", "Only products, variants and options have tags.");
                return;
            }
            Changes(entry.Tags, $"{path}.tags", action, (key, change, at) =>
            {
                const string expected = "This must be null, or an object with nothing but an optional value.";
                if (action == Action.Update && !CatalogBatchValues.TryReadTag(change.Previous, out _, out _)) Problem($"{at}.previous", expected);
                if (!CatalogBatchValues.TryReadTag(change.New, out var exists, out var value))
                {
                    Problem($"{at}.new", expected);
                    return;
                }
                // A tag can be taken off after the plugin that declared it is gone.
                if (!exists) return;

                if (!tags.TryGet(key, out var declared))
                {
                    if (!undoing) Problem(at, $"'{key}' is not a known tag.");
                    return;
                }
                if (!declared.AppliesTo.HasFlag(itemType!.Value))
                    Problem(at, $"The tag '{key}' can't be used on a {Name(type)}.");

                if (declared.ValueType == CatalogTagValueType.Items && value is { } list)
                {
                    if (!CheckItemKeys(list, $"{at}.new")) return;
                    value = CatalogBatchValues.ResolveItemKeys(list, _placeholderIds);
                }
                if (CatalogTagValues.Validate(declared, value) is { } problem) Problem($"{at}.new", problem);
            });
        }

        /// <summary>Checks the items a tag lists by key. Returns false if any are wrong.</summary>
        private bool CheckItemKeys(JsonElement list, string path)
        {
            var before = Problems.Count;
            foreach (var (itemType, key, hasId) in CatalogBatchValues.ItemKeys(list))
            {
                if (hasId) Problem(path, "A listed item needs either an id or a key, not both.");
                EntryType? expected = itemType switch
                {
                    "product" => EntryType.Product,
                    "variant" => EntryType.Variant,
                    "option" => EntryType.Option,
                    _ => null
                };
                if (expected is null) Problem(path, "A listed item must be a product, variant or option.");
                else CheckKey(key, expected.Value, path);
            }
            return Problems.Count == before;
        }

        private void CheckMetadata(CatalogBatchEntry entry, EntryType type, string path, Action action)
        {
            if (entry.Metadata is not null && type is (EntryType.ProductOption or EntryType.Category or EntryType.OptionGroup))
            {
                Problem($"{path}.metadata", "Only products, variants and options have metadata.");
                return;
            }
            Changes(entry.Metadata, $"{path}.metadata", action, (key, _, at) =>
            {
                if (string.IsNullOrWhiteSpace(key)) Problem(at, "A metadata key can't be blank.");
            });
        }

        /// <summary>Calls <paramref name="check"/> for every change that has the sides it needs.</summary>
        private void Changes(Dictionary<string, CatalogBatchChange>? changes, string path, Action action, Action<string, CatalogBatchChange, string> check)
        {
            foreach (var (name, change) in changes ?? [])
            {
                var at = $"{path}.{name}";
                if (change is null || change.New.ValueKind == JsonValueKind.Undefined)
                    Problem(at, "The new value is missing. Use null to clear it.");
                else if (action == Action.Update && change.Previous.ValueKind == JsonValueKind.Undefined)
                    Problem(at, "The previous value is missing. Use null if there was none.");
                else
                    check(name, change, at);
            }
        }

        /// <summary>Finds new categories that are inside each other. Loops through existing ones need the catalog.</summary>
        private void CheckParentLoops(List<CatalogBatchEntry> add)
        {
            var parents = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var entry in add)
                if (entry is { Type: EntryType.Category, Key: { } key } && Relation(entry, CatalogBatchRelations.ParentKey) is { } parent)
                    parents.TryAdd(key, parent);

            Each(add, "add", (entry, path) =>
            {
                if (entry is not { Type: EntryType.Category, Key: { } key }) return;
                var visited = new HashSet<string>(StringComparer.Ordinal);
                for (var current = key; parents.TryGetValue(current, out var parent) && visited.Add(current); current = parent)
                    if (parent == key)
                    {
                        Problem($"{path}.relations.{CatalogBatchRelations.ParentKey}", "A category can't be inside itself.");
                        return;
                    }
            });
        }

        private void Each(List<CatalogBatchEntry>? entries, string path, Action<CatalogBatchEntry, string> check, bool report = false)
        {
            for (var i = 0; i < (entries?.Count ?? 0); i++)
            {
                if (entries![i] is { } entry) check(entry, $"{path}[{i}]");
                else if (report) Problem($"{path}[{i}]", "This entry is empty.");
            }
        }

        private void Problem(string path, string message) => Problems.Add(new(path, message));

        private static bool IsMissing(Guid? id) => id is null || id == Guid.Empty;

        private static string? Relation(CatalogBatchEntry entry, string name) => entry.Relations?.GetValueOrDefault(name);

        private static Target? ProductOf(CatalogBatchEntry entry) => ToTarget(entry.ProductId, Relation(entry, CatalogBatchRelations.ProductKey));

        private static Target? OptionOf(CatalogBatchEntry entry) => ToTarget(entry.OptionId, Relation(entry, CatalogBatchRelations.OptionKey));

        private static Target? ToTarget(Guid? id, string? key) => id is null && key is null ? null : new Target(id, key);

        private static string Name(EntryType type) => type switch
        {
            EntryType.ProductOption => "option link",
            EntryType.OptionGroup   => "option group",
            _                       => type.ToString().ToLowerInvariant()
        };
    }
}
