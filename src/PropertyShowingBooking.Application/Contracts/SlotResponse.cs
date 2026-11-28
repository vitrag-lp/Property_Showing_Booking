using PropertyShowingBooking.Domain.ShowingSlots;

namespace PropertyShowingBooking.Application.Contracts;

public sealed record SlotResponse(
    Guid Id,
    string PropertyId,
    DateTimeOffset StartsAt,
    int DurationMinutes,
    int Capacity,
    int BookedSeats,
    int SeatsRemaining,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    public static SlotResponse From(ShowingSlot slot) => new(
        slot.Id,
        slot.PropertyId,
        slot.StartsAt,
        slot.DurationMinutes,
        slot.Capacity,
        slot.BookedSeats,
        slot.SeatsRemaining,
        slot.CreatedAt,
        slot.UpdatedAt);
}
