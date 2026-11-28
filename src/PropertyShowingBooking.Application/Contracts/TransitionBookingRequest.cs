namespace PropertyShowingBooking.Application.Contracts;

public sealed record TransitionBookingRequest(string To, string? Reason, string? Actor);
