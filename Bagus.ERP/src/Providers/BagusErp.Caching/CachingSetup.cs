using Microsoft.Extensions.Configuration;
using ZiggyCreatures.Caching.Fusion;
using ZiggyCreatures.Caching.Fusion.Backplane.StackExchangeRedis;
using ZiggyCreatures.Caching.Fusion.Serialization.SystemTextJson;

namespace BagusErp.Caching;

public enum CacheProvider { None, Hybrid, Fusion }

public static class CachingSetup
{
    /// <summary>
    /// Registers the cache chosen in Cache:Provider. Cache:Redis adds Redis or Valkey as the shared second level.
    /// With several nodes prefer Fusion: its Redis backplane also clears the memory of the other nodes, HybridCache only expires there.
    /// </summary>
    public static IServiceCollection AddErpCaching(this IServiceCollection services, IConfiguration config)
    {
        var provider = config.GetValue("Cache:Provider", CacheProvider.None);
        var redis = config["Cache:Redis"];
        if (provider == CacheProvider.None) return services;
        if (!string.IsNullOrWhiteSpace(redis)) services.AddStackExchangeRedisCache(o => { o.Configuration = redis; o.InstanceName = "bagus:"; });

        if (provider == CacheProvider.Hybrid) { services.AddHybridCache(); return services; }

        var fusion = services.AddFusionCache().WithOptions(o => o.WaitForInitialBackplaneSubscribe = true) // otherwise a node that just started can miss a change
            .WithDefaultEntryOptions(o =>
        {
            // Serve the last known value while the database or Redis is slow or down.
            o.IsFailSafeEnabled = true;
            o.FailSafeMaxDuration = TimeSpan.FromHours(1);
            o.DistributedCacheSoftTimeout = TimeSpan.FromMilliseconds(250);
            o.DistributedCacheHardTimeout = TimeSpan.FromSeconds(2);
            o.AllowBackgroundDistributedCacheOperations = true;
        });
        if (!string.IsNullOrWhiteSpace(redis))
            fusion.WithSerializer(new FusionCacheSystemTextJsonSerializer()).WithRegisteredDistributedCache().WithBackplane(new RedisBackplane(new RedisBackplaneOptions { Configuration = redis }));
        fusion.AsHybridCache();
        return services;
    }
}
