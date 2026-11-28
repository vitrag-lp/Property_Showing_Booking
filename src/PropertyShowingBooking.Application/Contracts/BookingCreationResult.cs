namespace PropertyShowingBooking.Application.Contracts;

public sealed record BookingCreationResult(BookingResponse Booking, bool Replayed);
