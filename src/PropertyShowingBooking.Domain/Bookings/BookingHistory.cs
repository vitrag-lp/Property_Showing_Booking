using PropertyShowingBooking.Domain.Common;

namespace PropertyShowingBooking.Domain.Bookings;

/// <summary>
/// Immutable audit trail entry. Rows are only ever inserted, never updated or
/// deleted, including when a booking is cancelled.
/// </summary>
public sealed class BookingHistory
{
    private BookingHistory()
    {
    }

    public long Id { get; private set; }

    public Guid BookingId { get; private set; }

    public BookingStatus? PreviousStatus { get; private set; }

    public BookingStatus NewStatus { get; private set; }

    public string Actor { get; private set; } = string.Empty;

    public string? Reason { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static BookingHistory CreateInitial(Guid bookingId, BookingActor actor, DateTimeOffset now) =>
        new()
        {
            BookingId = bookingId,
            PreviousStatus = null,
            NewStatus = BookingStatus.Confirmed,
            Actor = actor.ToWireValue(),
            Reason = null,
            CreatedAt = now.ToUniversalTime()
        };

    public static BookingHistory CreateTransition(
        Guid bookingId,
        BookingStatus previousStatus,
        BookingStatus newStatus,
        BookingActor actor,
        string? reason,
        DateTimeOffset now)
    {
        if (reason is { Length: > 500 })
        {
            throw new DomainValidationException("reason_too_long", "Reason must be at most 500 characters.");
        }

        return new BookingHistory
        {
            BookingId = bookingId,
            PreviousStatus = previousStatus,
            NewStatus = newStatus,
            Actor = actor.ToWireValue(),
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
            CreatedAt = now.ToUniversalTime()
        };
    }
}
