using Microsoft.EntityFrameworkCore;
using PropertyShowingBooking.Application.Abstractions;
using PropertyShowingBooking.Domain.Bookings;

namespace PropertyShowingBooking.Infrastructure.Persistence.Repositories;

public sealed class BookingRepository : IBookingRepository
{
    private readonly AppDbContext _db;

    public BookingRepository(AppDbContext db)
    {
        _db = db;
    }

    public Task AddAsync(Booking booking, CancellationToken cancellationToken = default) =>
        _db.Bookings.AddAsync(booking, cancellationToken).AsTask();

    public Task<Booking?> GetByIdNoTrackingAsync(Guid id, CancellationToken cancellationToken = default) =>
        _db.Bookings
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == id, cancellationToken);

    public Task<bool> ExistsActiveAsync(
        Guid slotId,
        string normalizedRenterEmail,
        CancellationToken cancellationToken = default) =>
        _db.Bookings
            .AsNoTracking()
            .AnyAsync(
                b => b.SlotId == slotId
                     && b.NormalizedRenterEmail == normalizedRenterEmail
                     && b.Status == BookingStatus.Confirmed,
                cancellationToken);

    public Task<int> TryTransitionAsync(
        Guid bookingId,
        BookingStatus targetStatus,
        CancellationToken cancellationToken = default)
    {
        var target = targetStatus.ToString();

        if (targetStatus == BookingStatus.Cancelled)
        {
            return _db.Database.ExecuteSqlInterpolatedAsync(
                $"""
                 UPDATE bookings AS b
                 SET status = {target},
                     updated_at = now()
                 WHERE b.id = {bookingId}
                   AND b.status = 'Confirmed'
                   AND EXISTS (
                       SELECT 1
                       FROM showing_slots AS s
                       WHERE s.id = b.slot_id
                         AND s.starts_at > now())
                 """,
                cancellationToken);
        }

        return _db.Database.ExecuteSqlInterpolatedAsync(
            $"""
             UPDATE bookings AS b
             SET status = {target},
                 updated_at = now()
             WHERE b.id = {bookingId}
               AND b.status = 'Confirmed'
               AND EXISTS (
                   SELECT 1
                   FROM showing_slots AS s
                   WHERE s.id = b.slot_id
                     AND s.starts_at <= now())
             """,
            cancellationToken);
    }
}
