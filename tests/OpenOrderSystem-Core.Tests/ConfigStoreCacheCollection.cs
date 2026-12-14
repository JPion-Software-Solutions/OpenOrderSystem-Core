namespace OpenOrderSystem.Core.Tests;

/// <summary>
/// Serializes test classes that write config keys others read. The config store's cache is static, so classes
/// running in parallel would see each other's values.
/// </summary>
[CollectionDefinition(Name)]
public sealed class ConfigStoreCacheCollection
{
    public const string Name = "Config store cache";
}
