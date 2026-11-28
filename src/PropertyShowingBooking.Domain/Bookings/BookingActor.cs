namespace PropertyShowingBooking.Domain.Bookings;

public enum BookingActor
{
    Owner = 0,
    Renter = 1,
    System = 2
}

public static class BookingActorExtensions
{
    public static string ToWireValue(this BookingActor actor) => actor switch
    {
        BookingActor.Owner => "owner",
        BookingActor.Renter => "renter",
        BookingActor.System => "system",
        _ => "system"
    };

    public static bool TryParse(string? value, out BookingActor actor)
    {
        actor = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        switch (value.Trim().ToLowerInvariant())
        {
            case "owner":
                actor = BookingActor.Owner;
                return true;
            case "renter":
                actor = BookingActor.Renter;
                return true;
            case "system":
                actor = BookingActor.System;
                return true;
            default:
                return false;
        }
    }
}
