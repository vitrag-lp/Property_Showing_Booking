using System.Data;
using PropertyShowingBooking.Domain.Bookings;
using PropertyShowingBooking.Domain.Idempotency;
using PropertyShowingBooking.Domain.ShowingSlots;
using PropertyShowingBooking.Application.Contracts;

namespace PropertyShowingBooking.Application.Abstractions;

public interface IUnitOfWork
{
    Task<IUnitOfWorkTransaction> BeginTransactionAsync(
        IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
        CancellationToken cancellationToken = default);

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

public interface IUnitOfWorkTransaction : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken = default);

    Task RollbackAsync(CancellationToken cancellationToken = default);
}

public interface ISlotRepository
{
    Task AddAsync(ShowingSlot slot, CancellationToken cancellationToken = default);

    Task<ShowingSlot?> GetByIdNoTrackingAsync(Guid id, CancellationToken cancellationToken = default);

    Task<PagedResult<SlotResponse>> ListAsync(ListSlotsQuery query, CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically reserves seats. Returns the number of rows updated (1 on success,
    /// 0 when the slot is full, already started, or missing). The guard and the
    /// increment execute as one SQL statement.
    /// </summary>
    Task<int> TryReserveSeatsAsync(Guid slotId, int partySize, CancellationToken cancellationToken = default);

    /// <summary>Atomically frees seats, never going below zero.</summary>
    Task<int> ReleaseSeatsAsync(Guid slotId, int partySize, CancellationToken cancellationToken = default);
}

public interface IBookingRepository
{
    Task AddAsync(Booking booking, CancellationToken cancellationToken = default);

    Task<Booking?> GetByIdNoTrackingAsync(Guid id, CancellationToken cancellationToken = default);

    Task<bool> ExistsActiveAsync(Guid slotId, string normalizedRenterEmail, CancellationToken cancellationToken = default);

    /// <summary>
    /// Performs a conditional status update that also enforces the slot time window
    /// inside SQL. Returns 1 when the transition won, 0 when it is no longer valid.
    /// </summary>
    Task<int> TryTransitionAsync(Guid bookingId, BookingStatus targetStatus, CancellationToken cancellationToken = default);
}

public interface IBookingHistoryRepository
{
    Task AddAsync(BookingHistory history, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BookingHistory>> ListByBookingIdAsync(Guid bookingId, CancellationToken cancellationToken = default);
}

public interface IIdempotencyStore
{
    /// <summary>
    /// Inserts the key with ON CONFLICT DO NOTHING. Returns true when this request
    /// owns the key, false when a previously committed request already used it.
    /// </summary>
    Task<bool> TryBeginAsync(string key, string requestHash, DateTimeOffset now, CancellationToken cancellationToken = default);

    Task<IdempotencyRecord?> GetAsync(string key, CancellationToken cancellationToken = default);

    Task CompleteAsync(
        string key,
        int statusCode,
        string responseBody,
        DateTimeOffset now,
        CancellationToken cancellationToken = default);
}

public interface ISlotReadCache
{
    Task<PagedResult<SlotResponse>> GetOrCreateListAsync(
        ListSlotsQuery query,
        Func<CancellationToken, Task<PagedResult<SlotResponse>>> factory,
        CancellationToken cancellationToken = default);

    /// <summary>Invalidates all cached slot list pages. Best-effort; never fails the caller.</summary>
    Task InvalidateAsync(CancellationToken cancellationToken = default);
}

public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    string? UserId { get; }

    IReadOnlyCollection<string> Roles { get; }
}
