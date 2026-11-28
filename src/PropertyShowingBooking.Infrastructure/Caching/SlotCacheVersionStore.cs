using System.Globalization;
using StackExchange.Redis;

namespace PropertyShowingBooking.Infrastructure.Caching;

public interface ISlotCacheVersionStore
{
    Task<long> GetAsync(CancellationToken cancellationToken = default);

    Task IncrementAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Redis-backed version token. Every slot/booking mutation increments it, which
/// makes all previously cached list pages unreachable across every API instance
/// without scanning or deleting keys.
/// </summary>
public sealed class RedisSlotCacheVersionStore : ISlotCacheVersionStore
{
    private const string VersionKey = "psb:slots:cache:version";
    private readonly IDatabase _database;

    public RedisSlotCacheVersionStore(IConnectionMultiplexer connectionMultiplexer)
    {
        _database = connectionMultiplexer.GetDatabase();
    }

    public async Task<long> GetAsync(CancellationToken cancellationToken = default)
    {
        var value = await _database.StringGetAsync(VersionKey).WaitAsync(cancellationToken);
        return value.HasValue
               && long.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var version)
            ? version
            : 0;
    }

    public async Task IncrementAsync(CancellationToken cancellationToken = default)
    {
        await _database.StringIncrementAsync(VersionKey).WaitAsync(cancellationToken);
    }
}

/// <summary>Single-instance fallback used when Redis is disabled (local dev/tests).</summary>
public sealed class MemorySlotCacheVersionStore : ISlotCacheVersionStore
{
    private long _version;

    public Task<long> GetAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Volatile.Read(ref _version));

    public Task IncrementAsync(CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _version);
        return Task.CompletedTask;
    }
}
