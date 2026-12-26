using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using OpenOrderSystem.Core.Data.DataModels.V2.Auth;
using OpenOrderSystem.Core.Data.DataModels.V2.Catalog;
using OpenOrderSystem.Core.Data.DataModels.V2.Core;
using OpenOrderSystem.Core.Data.DataModels.V2.Devices;
using OpenOrderSystem.Core.Data.DataModels.V2.EventBus;
using OpenOrderSystem.Core.Data.DataModels.V2.Interfaces.Catalog;
using OpenOrderSystem.Core.Data.DataModels.V2.Ordering;
using OpenOrderSystem.Core.Data.Interfaces;
using OpenOrderSystem.Core.Services.Catalog.Interfaces;
using OpenOrderSystem.Core.Services.EventBus.Events.Interfaces;

namespace OpenOrderSystem.Core.Data.DataModels.V2;

public class OosDbContext : IdentityDbContext<OosUser>, IConfigurationStoreContext, ICatalogDataContext
{
    // ----------------------------
    // Core Models
    // ----------------------------
    public DbSet<SystemConfig> Configuration { get; set; }

    public DbSet<MaintenanceBypassToken> MaintenanceBypassTokens { get; set; }

    // -----------------------------
    // Auth (V2)
    // -----------------------------

    /// <summary>
    /// API keys. A key acts as its own service account (<see cref="OosUser.CreateSystemUser"/>), which links back to it
    /// through <see cref="OosUser.ApiKeyId"/>.
    /// </summary>
    public DbSet<ApiKey> ApiKeys { get; set; }

    // -----------------------------
    // Catalog (V2)
    // -----------------------------

    /// <summary>
    /// Live product catalog entries (current state).
    /// </summary>
    public DbSet<Product> Products { get; set; }

    /// <summary>
    /// Hierarchical grouping for products (category tree).
    /// </summary>
    public DbSet<ProductGroup> ProductGroups  { get; set; }

    /// <summary>
    /// Purchasable variations of products (e.g., size, package, configuration).
    /// </summary>
    public DbSet<Variant> Variants  { get; set; }

    /// <summary>
    /// Hierarchical grouping for variants (optional taxonomy).
    /// </summary>
    public DbSet<VariantGroup> VariantGroups  { get; set; }

    /// <summary>
    /// Selectable options/add-ons that can be attached to products/variants.
    /// </summary>
    public DbSet<Option> Options  { get; set; }

    /// <summary>
    /// Hierarchical grouping for options (e.g., "Sauces", "Toppings", "Extras").
    /// </summary>
    public DbSet<OptionGroup> OptionGroups  { get; set; }

    /// <summary>
    /// Join table defining which options are available/included for a given product,
    /// including default state and optional overrides.
    /// </summary>
    public DbSet<ProductOption> ProductOptions  { get; set; }

    /// <summary>
    /// Tags on products. A tag drives behavior; information about an item is metadata.
    /// </summary>
    public DbSet<ProductTag> ProductTags { get; set; }

    /// <summary>
    /// Tags on variants.
    /// </summary>
    public DbSet<VariantTag> VariantTags { get; set; }

    /// <summary>
    /// Tags on options.
    /// </summary>
    public DbSet<OptionTag> OptionTags { get; set; }

    /// <summary>
    /// Media assets tracked by the catalog (images, audio, video, files).
    /// </summary>
    public DbSet<Media> Media { get; set; }

    /// <summary>
    /// Media collections/albums (grouping) for catalog usage.
    /// </summary>
    public DbSet<MediaGroup> MediaGroups  { get; set; }

    /// <summary>
    /// Immutable historical snapshots of a product graph (product + variants/options/media) at a point in time.
    /// Used for audit/history and order stability.
    /// </summary>
    public DbSet<ProductSnapshot> ProductSnapshots  { get; set; }

    /// <summary>
    /// Batches of catalog changes: waiting, applied and finished ones.
    /// </summary>
    public DbSet<StoredCatalogBatch> CatalogBatches { get; set; }

    // -----------------------------
    // Devices (V2)
    // -----------------------------

    /// <summary>
    /// Registered devices and integration endpoints in the OOS device registry.
    /// </summary>
    public DbSet<DeviceHead> Devices { get; set; }

    // -----------------------------
    // Event bus (V2)
    // -----------------------------

    /// <summary>
    /// The transactional outbox: system events raised through
    /// <see cref="Services.EventBus.Events.Interfaces.ISystemEventBus"/>, saved in the same transaction as the
    /// change that raised them, waiting for or already handled by the dispatcher.
    /// </summary>
    public DbSet<OutboxEvent> OutboxEvents { get; set; }

    /// <summary>
    /// Data-driven rules that decide which actions run when a system event is dispatched.
    /// </summary>
    public DbSet<EventRule> EventRules { get; set; }

    /// <summary>
    /// Rule actions the dispatcher queued for events that matched rules, waiting for or already run by the
    /// action worker.
    /// </summary>
    public DbSet<QueuedRuleAction> QueuedRuleActions { get; set; }

    
    // -----------------------------
    // Ordering (V2)
    // -----------------------------
    
    /// <summary>
    /// Stage chains: each main chain is an order fulfillment workflow, each shadow chain a view of one.
    /// </summary>
    public DbSet<OrderStageHeader> OrderStageHeaders { get; set; }

    /// <summary>
    /// The configured stages that make up the stage chains.
    /// </summary>
    public DbSet<OrderStage> OrderStages { get; set; }

    /// <summary>
    /// Order header records tracking customer orders through the fulfillment workflow.
    /// </summary>
    public DbSet<OrderHeader> Orders { get; set; }

    /// <summary>
    /// Individual line items belonging to customer orders.
    /// </summary>
    public DbSet<OrderLine> OrderLines { get; set; }

    /// <summary>
    /// Customer records associated with orders, subject to the configured data retention policy.
    /// </summary>
    public DbSet<CustomerRecord> CustomerRecords { get; set; }
    
    /// <summary>
    /// Orders currently queued for future fulfillment, awaiting promotion into the active stage chain.
    /// </summary>
    public DbSet<OrderQueue> OrderQueue { get; set; }
    
    /// <summary>
    /// Active draft orders managed by the cart service write-through cache.
    /// Rows are transient — created at cart creation and removed by the cart GC job
    /// after the short disposed TTL (following submission or cancellation) or the
    /// long abandoned TTL (based on <see cref="Cart.LastActive"/>).
    /// </summary>
    public DbSet<Cart> Carts { get; set; }
    
    public OosDbContext(DbContextOptions<OosDbContext> options) : base(options) { }

    /// <summary>
    /// Used by the provider-specific subclasses in <see cref="OpenOrderSystem.Core.Data.Providers"/>,
    /// which each own a separate migration set.
    /// </summary>
    protected OosDbContext(DbContextOptions options) : base(options) { }

    public Task<int> SaveChangesAsync() => base.SaveChangesAsync();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
        configurationBuilder.Properties<decimal?>().HavePrecision(18, 2);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // A service account belongs to one API key, and a key has at most one account. The key's row outlives a
        // revocation (RevokedAt), so deleting a key that still has its account is refused rather than cascaded.
        modelBuilder.Entity<OosUser>()
            .Property(u => u.ApiKeyId)
            .HasMaxLength(8);
        modelBuilder.Entity<OosUser>()
            .HasOne(u => u.ApiKey)
            .WithOne(k => k.User)
            .HasForeignKey<OosUser>(u => u.ApiKeyId)
            .OnDelete(DeleteBehavior.Restrict);

        // An API key's account is a service account, and a service account never signs in with a password.
        // Enforced in the database so no code path (or hand edit) can give a key a login. Double-quoted identifiers
        // work on every provider (SQL Server's connections run with QUOTED_IDENTIFIER on).
        const int serviceAccount = (int)UserFlags.ServiceAccount;
        modelBuilder.Entity<OosUser>().ToTable(t =>
        {
            t.HasCheckConstraint("CK_User_KeyIsService",
                $"\"ApiKeyId\" IS NULL OR (\"Flags\" & {serviceAccount}) = {serviceAccount}");
            t.HasCheckConstraint("CK_User_ServiceNoPassword",
                $"\"PasswordHash\" IS NULL OR (\"Flags\" & {serviceAccount}) = 0");
        });

        // DeviceConfig composite PK
        modelBuilder.Entity<DeviceConfig>()
            .HasKey(x => new { x.DeviceId, x.Key });

        // DeviceHead unique index on Key
        modelBuilder.Entity<DeviceHead>()
            .HasIndex(d => d.Key)
            .IsUnique()
            .HasDatabaseName("UIX_DeviceHead_Key");
        
        // The dispatcher reads unprocessed events (ProcessedAt IS NULL) in OccurredAt order.
        modelBuilder.Entity<OutboxEvent>()
            .HasIndex(e => new { e.ProcessedAt, e.OccurredAt })
            .HasDatabaseName("IX_OutboxEvent_ProcessedAt_OccurredAt");

        // The dispatcher loads the rules for one event key in Priority order.
        modelBuilder.Entity<EventRule>()
            .HasIndex(r => new { r.EventKey, r.Priority })
            .HasDatabaseName("IX_EventRule_EventKey_Priority");

        // One row per action of a matched rule, per event: an event is never queued twice.
        modelBuilder.Entity<QueuedRuleAction>()
            .HasIndex(a => new { a.EventId, a.RuleId, a.ActionIndex })
            .IsUnique()
            .HasDatabaseName("UIX_QueuedRuleAction_EventId_RuleId_ActionIndex");

        // The worker reads pending actions in QueuedAt, Sequence order.
        modelBuilder.Entity<QueuedRuleAction>()
            .HasIndex(a => new { a.Status, a.QueuedAt, a.Sequence })
            .HasDatabaseName("IX_QueuedRuleAction_Status_QueuedAt_Sequence");

        // OrderHeader indexes
        modelBuilder.Entity<OrderHeader>()
            .HasIndex(o => o.StageAdvanceTime)
            .HasDatabaseName("IX_OrderHeader_StageAdvanceTime");

        modelBuilder.Entity<OrderHeader>()
            .HasIndex(o => o.AssignedTimeSlot)
            .HasDatabaseName("IX_OrderHeader_AssignedTimeSlot");

        // OrderQueue indexes
        modelBuilder.Entity<OrderQueue>()
            .HasIndex(q => q.ScheduledFor)
            .HasDatabaseName("IX_OrderQueue_ScheduledFor");

        modelBuilder.Entity<OrderHeader>()
            .HasIndex(o => o.OrderNumber)
            .IsUnique()
            .HasDatabaseName("UIX_OrderHeader_OrderNumber");

        modelBuilder.Entity<ProductOption>()
            .HasKey(x => new { x.ProductId, x.OptionId });

        // Every catalog read filters on ArchivedUtc
        modelBuilder.Entity<Product>()
            .HasIndex(p => p.ArchivedUtc)
            .HasDatabaseName("IX_Product_ArchivedUtc");

        // Finds what is due: scheduled batches by start, and applied ones by end.
        modelBuilder.Entity<StoredCatalogBatch>()
            .HasIndex(b => new { b.Status, b.StartUtc })
            .HasDatabaseName("IX_CatalogBatch_Status_StartUtc");
        modelBuilder.Entity<StoredCatalogBatch>()
            .HasIndex(b => new { b.Status, b.EndUtc })
            .HasDatabaseName("IX_CatalogBatch_Status_EndUtc");

        ConfigureTags<Product, ProductTag>(modelBuilder);
        ConfigureTags<Variant, VariantTag>(modelBuilder);
        ConfigureTags<Option, OptionTag>(modelBuilder);

        // Products are archived, never deleted. Restrict these deletes so a stray hard delete
        // fails instead of cascading through snapshots into order history.
        modelBuilder.Entity<ProductSnapshot>()
            .HasOne(s => s.Product)
            .WithMany(p => p.Snapshots)
            .HasForeignKey(s => s.ProductId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<OrderLine>()
            .HasOne(l => l.ProductSnapshot)
            .WithMany()
            .HasForeignKey(l => l.ProductSnapshotId)
            .OnDelete(DeleteBehavior.Restrict);

        // Variant SKUs are unique when present (NULLs are excluded on every provider)
        modelBuilder.Entity<Variant>()
            .HasIndex(v => v.Sku)
            .IsUnique()
            .HasDatabaseName("UIX_Variant_Sku");

        modelBuilder.Entity<OrderHeader>().OwnsMany(o => o.StageHistory);

        // A stage with queued orders waiting to enter it can't be deleted
        modelBuilder.Entity<OrderQueue>()
            .HasOne(q => q.EntryStage)
            .WithMany()
            .HasForeignKey(q => q.EntryStageId)
            .OnDelete(DeleteBehavior.Restrict);

        // OrderStage is a doubly-linked list — two independent self-referencing one-to-one FKs.
        modelBuilder.Entity<OrderStage>()
            .HasOne(s => s.NextStage)
            .WithOne()
            .HasForeignKey<OrderStage>(s => s.NextStageId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<OrderStage>()
            .HasOne(s => s.PreviousStage)
            .WithOne()
            .HasForeignKey<OrderStage>(s => s.PreviousStageId)
            .OnDelete(DeleteBehavior.Restrict);

        // A chain can't be deleted while it still has stages or shadow chains.
        modelBuilder.Entity<OrderStage>()
            .HasOne(s => s.Header)
            .WithMany(h => h.Stages)
            .HasForeignKey(s => s.HeaderId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<OrderStageHeader>()
            .HasOne(h => h.ShadowOf)
            .WithMany(h => h.Shadows)
            .HasForeignKey(h => h.ShadowOfHeaderId)
            .OnDelete(DeleteBehavior.Restrict);

        // Deleting an anchor stage clears the shadow stages' anchors. Client-side only: SQL Server rejects
        // SET NULL on a self-referencing FK, so the shadow stages must be loaded in the deleting context.
        modelBuilder.Entity<OrderStage>()
            .HasOne(s => s.ShadowAnchorStage)
            .WithMany()
            .HasForeignKey(s => s.ShadowAnchorStageId)
            .OnDelete(DeleteBehavior.ClientSetNull);
    }

    private static void ConfigureTags<TItem, TTag>(ModelBuilder modelBuilder)
        where TItem : class, ICatalogItem<TTag>
        where TTag : CatalogTag, new()
    {
        modelBuilder.Entity<TTag>().HasKey(t => new { t.ItemId, t.Key });
        // Finds everything with a given tag.
        modelBuilder.Entity<TTag>().HasIndex(t => t.Key);
        modelBuilder.Entity<TItem>().HasMany<TTag>(nameof(ICatalogItem<TTag>.Tags)).WithOne()
            .HasForeignKey(t => t.ItemId).OnDelete(DeleteBehavior.Cascade);
        // Loaded with their item everywhere, so no query can forget them.
        modelBuilder.Entity<TItem>().Navigation(nameof(ICatalogItem<TTag>.Tags)).AutoInclude();
    }
}
