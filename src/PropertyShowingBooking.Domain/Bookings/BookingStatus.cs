namespace PropertyShowingBooking.Domain.Bookings;

public enum BookingStatus
{
    Confirmed = 0,
    Cancelled = 1,
    Attended = 2,
    NoShow = 3
}

public static class BookingStatusExtensions
{
    public static bool IsFinal(this BookingStatus status) =>
        status is BookingStatus.Cancelled or BookingStatus.Attended or BookingStatus.NoShow;

    public static bool IsActive(this BookingStatus status) => status == BookingStatus.Confirmed;
}
