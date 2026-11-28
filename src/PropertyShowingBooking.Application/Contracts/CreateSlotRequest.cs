namespace PropertyShowingBooking.Application.Contracts;

public sealed record CreateSlotRequest(
    string PropertyId,
    DateTimeOffset StartsAt,
    int DurationMinutes,
    int Capacity);
