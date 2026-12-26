using System.Reflection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenOrderSystem.Core.Services.Catalog;
using OpenOrderSystem.Core.Services.Catalog.Interfaces;
using OpenOrderSystem.Core.Services.Catalog.Tags;
using OpenOrderSystem.Core.Services.Ordering.CartServices;
using OpenOrderSystem.Core.Services.Ordering.CartServices.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.OrderNumbers;
using OpenOrderSystem.Core.Services.Ordering.OrderNumbers.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.Placement;
using OpenOrderSystem.Core.Services.Ordering.Placement.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.Queries;
using OpenOrderSystem.Core.Services.Ordering.Queries.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.Reporting;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;
using OpenOrderSystem.Core.Services.Ordering.Stages;
using OpenOrderSystem.Core.Services.Ordering.Stages.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.Timekeeping;
using OpenOrderSystem.Core.Services.Ordering.Timekeeping.Interfaces;

namespace OpenOrderSystem.Core.Services.__BuilderExtensions;

/// <summary>
/// The catalog and ordering service group. Ordering processes every order, whatever channel it comes
/// from, and builds on the catalog, so <see cref="AddOosOrderingServices"/> includes it.
/// <see cref="AddOosCatalogServices"/> is separate only for boot modes that need product data without
/// order processing.
/// </summary>
/// <remarks>
/// Both need <see cref="DatabaseBuilderExtensions.AddOosDatabaseServices"/>. Ordering also needs
/// <see cref="ConfigurationBuilderExtensions.AddOosConfigurationServices"/>, and the event bus group
/// (<see cref="EventBusBuilderExtensions.AddOosEventBusServices"/>): order placement raises
/// <c>order.placed</c> through <see cref="EventBus.Interfaces.ISystemEventBus"/>. Neither is registered
/// here; a boot mode using ordering adds them itself.
/// </remarks>
public static class OrderingBuilderExtensions
{
    /// <summary>Registers the product catalog and the tags it accepts. Safe to call more than once.</summary>
    /// <remarks>
    /// Tags are found by scanning the loaded assemblies (see <see cref="CatalogTagAttribute"/>), so load plugin
    /// assemblies before calling this.
    /// </remarks>
    /// <exception cref="InvalidOperationException">Thrown, listing every problem, if a tag declaration is invalid.</exception>
    public static WebApplicationBuilder AddOosCatalogServices(this WebApplicationBuilder bob)
    {
        if (bob.Services.All(d => d.ServiceType != typeof(ICatalogTagRegistry)))
            bob.Services.AddSingleton<ICatalogTagRegistry>(CatalogTagRegistry.FromLoadedAssemblies());

        // One catalog per scope; readers and the manager share it.
        bob.Services.TryAddScoped<CatalogService>();
        bob.Services.TryAddScoped<ICatalogManager>(sp => sp.GetRequiredService<CatalogService>());
        bob.Services.TryAddScoped<IReadOnlyCatalog>(sp => sp.GetRequiredService<CatalogService>());
        bob.Services.TryAddScoped<ICatalogBatchStore>(sp => sp.GetRequiredService<CatalogService>());

        return bob;
    }

    /// <summary>Registers carts, pickup timekeeping, order placement, order stages, order queries and reporting, plus the catalog.</summary>
    /// <remarks>
    /// <para>
    /// Report sections are found by scanning the loaded assemblies (see <see cref="AddOrderReportSections"/>), so
    /// load plugin assemblies before calling this.
    /// </para>
    /// <para>
    /// Also adds timekeeping's <c>Accepting_Orders</c> entry to the ping response, so call this before the app is
    /// built. Ping data is locked after that.
    /// </para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">Thrown if report section registration fails. See <see cref="AddOrderReportSections"/>.</exception>
    public static WebApplicationBuilder AddOosOrderingServices(this WebApplicationBuilder bob)
    {
        ArgumentNullException.ThrowIfNull(bob);

        AddOrderReportSections(bob.Services);

        bob.AddOosCatalogServices();

        // Singletons: in-memory state shared across requests (cart cache, pickup slot holds).
        bob.Services.AddSingleton<ICartCacheService, CartCacheService>();
        bob.Services.AddSingleton<ITimekeepingService, TimekeepingService>();
        TimekeepingService.RegisterPing();

        // Scoped: per-request business logic.
        bob.Services.AddScoped<ICartService, CartService>();
        bob.Services.AddScoped<IConfirmationNumberCodec, ConfirmationNumberCodec>();
        bob.Services.AddScoped<IOrderPlacementService, OrderPlacementService>();
        bob.Services.AddScoped<IOrderStageService, OrderStageService>();
        bob.Services.AddScoped<IOrderStageChainEditor, OrderStageChainEditor>();
        bob.Services.AddScoped<IOrderQueryService, DatabaseOrderQueryService>();
        bob.Services.AddScoped<IOrderReportingService, DatabaseOrderReportingService>();

        return bob;
    }

    /// <summary>
    /// Scans every loaded assembly that can contain report sections and registers the singleton
    /// <see cref="IOrderReportSectionCatalog"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every non-abstract class with <see cref="ReportSectionAttribute"/> is created once with its public
    /// parameterless constructor and added to the catalog, which is what
    /// <see cref="OrderReportBob.WithAllSections"/> expands to. Sections are not registered in DI themselves; the
    /// builder's extension methods create them.
    /// </para>
    /// <para>
    /// Only this assembly and assemblies that reference it are scanned (see
    /// <see cref="AttributedTypeScanner.FindAttributed{TAttribute}"/>). Does nothing if the catalog is already
    /// registered.
    /// </para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// Thrown, listing every problem and the types and assemblies involved, if an assembly's types cannot be
    /// loaded, two sections share a key, a key is blank, or a class with the attribute does not implement
    /// <see cref="IOrderReportSection"/>, is an open generic type, has no public parameterless constructor, throws
    /// from it, or reports a <see cref="IOrderReportSection.Key"/> different from its attribute's. Nothing is
    /// registered when this is thrown.
    /// </exception>
    private static void AddOrderReportSections(IServiceCollection services)
    {
        if (services.Any(d => d.ServiceType == typeof(IOrderReportSectionCatalog))) return;

        var errors = new List<string>();
        var found = AttributedTypeScanner.FindAttributed<ReportSectionAttribute>(
            typeof(IOrderReportSection), a => a.Key, "Report section", errors);

        var sections = new List<IOrderReportSection>(found.Count);
        foreach (var (type, attribute) in found)
        {
            // Already reported by the scan.
            if (!typeof(IOrderReportSection).IsAssignableFrom(type) || type.IsGenericTypeDefinition) continue;

            var name = AttributedTypeScanner.Describe(type);
            if (type.GetConstructor(Type.EmptyTypes) is null)
            {
                errors.Add($"{name} has [ReportSection(\"{attribute.Key}\")] but no public parameterless constructor, which {nameof(OrderReportBob.WithAllSections)} needs to create it with its defaults.");
                continue;
            }

            IOrderReportSection section;
            try
            {
                section = (IOrderReportSection)Activator.CreateInstance(type)!;
            }
            catch (TargetInvocationException ex)
            {
                errors.Add($"{name} threw from its parameterless constructor: {ex.InnerException?.Message ?? ex.Message}");
                continue;
            }

            if (!string.Equals(section.Key, attribute.Key, StringComparison.Ordinal))
                errors.Add($"{name} has [ReportSection(\"{attribute.Key}\")] but its {nameof(IOrderReportSection.Key)} is \"{section.Key}\". They must match.");
            else
                sections.Add(section);
        }

        AttributedTypeScanner.ThrowIfAny(errors, "Report section registration failed:");

        services.AddSingleton<IOrderReportSectionCatalog>(new OrderReportSectionCatalog(sections));
    }
}
