using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PropertyShowingBooking.Application.Abstractions;
using PropertyShowingBooking.Application.Contracts;

namespace PropertyShowingBooking.Infrastructure.Caching;

public sealed class SlotReadCache : ISlotReadCache
{
    private readonly HybridCache _cache;
    private readonly ISlotCacheVersionStore _versionStore;
    private readonly CacheOptions _options;
    private readonly ILogger<SlotReadCache> _logger;

    public SlotReadCache(
        HybridCache cache,
        ISlotCacheVersionStore versionStore,
        IOptions<CacheOptions> options,
        ILogger<SlotReadCache> logger)
    {
        _cache = cache;
        _versionStore = versionStore;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<PagedResult<SlotResponse>> GetOrCreateListAsync(
        ListSlotsQuery query,
        Func<CancellationToken, Task<PagedResult<SlotResponse>>> factory,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var version = await _versionStore.GetAsync(cancellationToken);
            var key = BuildKey(version, query);

            var entryOptions = new HybridCacheEntryOptions
            {
                Expiration = TimeSpan.FromSeconds(Math.Max(1, _options.ListTtlSeconds)),
                LocalCacheExpiration = TimeSpan.FromSeconds(Math.Max(1, _options.LocalTtlSeconds))
            };

            return await _cache.GetOrCreateAsync(
                key,
                async token => await factory(token),
                entryOptions,
                cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            // Caching is an optimization only. If Redis is unavailable the read
            // still succeeds from PostgreSQL, which is the source of truth.
            _logger.LogWarning(exception, "Slot read cache unavailable; falling back to the database.");
            return await factory(cancellationToken);
        }
    }

    public async Task InvalidateAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _versionStore.IncrementAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to invalidate the slot read cache version.");
        }
    }

    private static string BuildKey(long version, ListSlotsQuery query)
    {
        var from = query.From?.ToUniversalTime().ToString("O") ?? "-";
        var to = query.To?.ToUniversalTime().ToString("O") ?? "-";
        var raw = $"{query.PropertyId?.Trim()}|{from}|{to}|{query.Page ?? 1}|{query.PageSize ?? ListSlotsQuery.DefaultPageSize}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();
        return $"psb:slots:list:v{version}:{hash}";
    }
}
