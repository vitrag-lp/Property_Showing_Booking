using Microsoft.EntityFrameworkCore;
using PropertyShowingBooking.Application.Abstractions;
using PropertyShowingBooking.Domain.Idempotency;

namespace PropertyShowingBooking.Infrastructure.Persistence.Repositories;

public sealed class IdempotencyStore : IIdempotencyStore
{
    private readonly AppDbContext _db;

    public IdempotencyStore(AppDbContext db)
    {
        _db = db;
    }

    public async Task<bool> TryBeginAsync(
        string key,
        string requestHash,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        // ON CONFLICT DO NOTHING makes this race-free across instances: a
        // concurrent request with the same key blocks on the unique index until
        // the owning transaction commits or rolls back, then either sees the
        // committed row (0 rows inserted) or becomes the owner (1 row inserted).
        var affected = await _db.Database.ExecuteSqlInterpolatedAsync(
            $"""
             INSERT INTO idempotency_records ("key", request_hash, created_at)
             VALUES ({key}, {requestHash}, {now})
             ON CONFLICT ("key") DO NOTHING
             """,
            cancellationToken);

        return affected == 1;
    }

    public Task<IdempotencyRecord?> GetAsync(string key, CancellationToken cancellationToken = default) =>
        _db.IdempotencyRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Key == key, cancellationToken);

    public async Task CompleteAsync(
        string key,
        int statusCode,
        string responseBody,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        var affected = await _db.Database.ExecuteSqlInterpolatedAsync(
            $"""
             UPDATE idempotency_records
             SET response_status_code = {statusCode},
                 response_body = {responseBody},
                 completed_at = {now}
             WHERE "key" = {key}
             """,
            cancellationToken);

        if (affected != 1)
        {
            throw new InvalidOperationException($"Idempotency record '{key}' disappeared while completing it.");
        }
    }
}
