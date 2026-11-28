using PropertyShowingBooking.Domain.Bookings;

namespace PropertyShowingBooking.Application.Contracts;

public sealed record BookingResponse(
    Guid Id,
    Guid SlotId,
    string RenterEmail,
    int PartySize,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    public static BookingResponse From(Booking booking) => new(
        booking.Id,
        booking.SlotId,
        booking.RenterEmail,
        booking.PartySize,
        booking.Status.ToString(),
        booking.CreatedAt,
        booking.UpdatedAt);

    public static BookingResponse From(Booking booking, BookingStatus status, DateTimeOffset updatedAt) => new(
        booking.Id,
        booking.SlotId,
        booking.RenterEmail,
        booking.PartySize,
        status.ToString(),
        booking.CreatedAt,
        updatedAt);
}
