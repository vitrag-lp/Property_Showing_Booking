using PropertyShowingBooking.Domain.Bookings;

namespace PropertyShowingBooking.Application.Contracts;

public sealed record BookingHistoryResponse(
    Guid BookingId,
    string? PreviousStatus,
    string NewStatus,
    DateTimeOffset Timestamp,
    string Actor,
    string? Reason)
{
    public static BookingHistoryResponse From(BookingHistory history) => new(
        history.BookingId,
        history.PreviousStatus?.ToString(),
        history.NewStatus.ToString(),
        history.CreatedAt,
        history.Actor,
        history.Reason);
}
