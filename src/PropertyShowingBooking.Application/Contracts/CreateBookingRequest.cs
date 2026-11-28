namespace PropertyShowingBooking.Application.Contracts;

public sealed record CreateBookingRequest(string RenterEmail, int PartySize);
