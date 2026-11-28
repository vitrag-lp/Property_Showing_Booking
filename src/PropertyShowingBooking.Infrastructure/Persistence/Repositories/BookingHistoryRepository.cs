using Microsoft.EntityFrameworkCore;
using PropertyShowingBooking.Application.Abstractions;
using PropertyShowingBooking.Domain.Bookings;

namespace PropertyShowingBooking.Infrastructure.Persistence.Repositories;

public sealed class BookingHistoryRepository : IBookingHistoryRepository
{
    private readonly AppDbContext _db;

    public BookingHistoryRepository(AppDbContext db)
    {
        _db = db;
    }

    public Task AddAsync(BookingHistory history, CancellationToken cancellationToken = default) =>
        _db.BookingHistory.AddAsync(history, cancellationToken).AsTask();

    public async Task<IReadOnlyList<BookingHistory>> ListByBookingIdAsync(
        Guid bookingId,
        CancellationToken cancellationToken = default) =>
        await _db.BookingHistory
            .AsNoTracking()
            .Where(h => h.BookingId == bookingId)
            .OrderBy(h => h.CreatedAt)
            .ThenBy(h => h.Id)
            .ToListAsync(cancellationToken);
}
