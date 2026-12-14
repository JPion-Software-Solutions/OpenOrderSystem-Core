using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenOrderSystem.Core.Data.DataModels.V2;
using OpenOrderSystem.Core.Services.Catalog.Interfaces;
using OpenOrderSystem.Core.Services.Config.Interfaces;
using OpenOrderSystem.Core.Services.EventBus.Events.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.CartServices.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.OrderNumbers.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.Placement.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.Reporting.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.Reporting.ReportBob;
using OpenOrderSystem.Core.Services.Ordering.Stages.Interfaces;
using OpenOrderSystem.Core.Services.Ordering.Timekeeping.Interfaces;
using OpenOrderSystem.Core.Services.__BuilderExtensions;

namespace OpenOrderSystem.Core.Tests.Services.BuilderExtensions;

/// <summary>The ordering group's registrations resolve, with no singleton capturing a scoped service.</summary>
public class OrderingBuilderExtensionsTests
{
    /// <summary>
    /// A builder with stand-ins for what the database, configuration and event bus groups provide. The
    /// stand-ins are never called; only the dependency graph and lifetimes are checked.
    /// </summary>
    private static WebApplicationBuilder BuilderWithDependencies()
    {
        var bob = WebApplication.CreateBuilder();
        bob.Services.AddSingleton<IDbContextFactory<OosDbContext>, UnusedContextFactory>();
        bob.Services.AddScoped<IConfigurationStore>(_ => throw new NotSupportedException());
        bob.Services.AddScoped<ITimeNormalizationService>(_ => throw new NotSupportedException());
        bob.Services.AddSingleton<ISystemEventBus>(_ => throw new NotSupportedException());
        return bob;
    }

    private static ServiceProvider Validate(IServiceCollection services)
        => services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

    [Fact]
    public void Ordering_RegistersEveryServiceWithValidLifetimes()
    {
        var bob = BuilderWithDependencies();
        bob.AddOosOrderingServices();

        using var provider = Validate(bob.Services);

        Assert.Equal(ServiceLifetime.Singleton, Lifetime<ICartCacheService>(bob.Services));
        Assert.Equal(ServiceLifetime.Singleton, Lifetime<ITimekeepingService>(bob.Services));
        Assert.Equal(ServiceLifetime.Scoped, Lifetime<ICartService>(bob.Services));
        Assert.Equal(ServiceLifetime.Scoped, Lifetime<IConfirmationNumberCodec>(bob.Services));
        Assert.Equal(ServiceLifetime.Scoped, Lifetime<IOrderPlacementService>(bob.Services));
        Assert.Equal(ServiceLifetime.Scoped, Lifetime<IOrderStageService>(bob.Services));
    }

    [Fact]
    public void Ordering_FindsEveryBuiltInReportSection()
    {
        var bob = BuilderWithDependencies();
        bob.AddOosOrderingServices();

        using var provider = Validate(bob.Services);
        var catalog = provider.GetRequiredService<IOrderReportSectionCatalog>();

        Assert.Equal(
            [CanceledSection.KeyName, CompSection.KeyName, ProductsSection.KeyName, SalesSection.KeyName,
             SalesByHourSection.KeyName, SalesByOriginSection.KeyName, StatusSection.KeyName, WasteSection.KeyName],
            catalog.Sections.Select(s => s.Key));
    }

    [Fact]
    public void Catalog_ReaderAndManagerShareOneInstancePerScope()
    {
        var bob = BuilderWithDependencies();
        bob.AddOosCatalogServices();

        using var provider = Validate(bob.Services);
        using var scope = provider.CreateScope();

        Assert.Same(scope.ServiceProvider.GetRequiredService<ICatalogManager>(),
            scope.ServiceProvider.GetRequiredService<IReadOnlyCatalog>());
    }

    [Fact]
    public void Catalog_CalledTwice_RegistersOnce()
    {
        var bob = BuilderWithDependencies();
        bob.AddOosCatalogServices();
        bob.AddOosOrderingServices();

        Assert.Single(bob.Services, d => d.ServiceType == typeof(IReadOnlyCatalog));
        Assert.Single(bob.Services, d => d.ServiceType == typeof(ICatalogManager));
    }

    private sealed class UnusedContextFactory : IDbContextFactory<OosDbContext>
    {
        public OosDbContext CreateDbContext() => throw new NotSupportedException();
    }

    private static ServiceLifetime Lifetime<T>(IServiceCollection services)
        => services.Single(d => d.ServiceType == typeof(T)).Lifetime;
}
