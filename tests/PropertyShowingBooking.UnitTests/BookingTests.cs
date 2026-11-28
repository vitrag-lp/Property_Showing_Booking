using PropertyShowingBooking.Domain.Bookings;
using PropertyShowingBooking.Domain.Common;

namespace PropertyShowingBooking.UnitTests;

public sealed class BookingTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_WithValidData_StartsConfirmedAndNormalizesEmail()
    {
        var booking = Booking.Create(Guid.NewGuid(), "  Renter@Example.COM  ", 3, Now);

        Assert.NotEqual(Guid.Empty, booking.Id);
        Assert.Equal(BookingStatus.Confirmed, booking.Status);
        Assert.Equal("Renter@Example.COM", booking.RenterEmail);
        Assert.Equal("renter@example.com", booking.NormalizedRenterEmail);
        Assert.Equal(3, booking.PartySize);
        Assert.Equal(Now, booking.CreatedAt);
        Assert.Equal(Now, booking.UpdatedAt);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_WithPartySizeBelowMinimum_Throws(int partySize)
    {
        var exception = Assert.Throws<DomainValidationException>(() =>
            Booking.Create(Guid.NewGuid(), "renter@example.com", partySize, Now));

        Assert.Equal("invalid_party_size", exception.Code);
    }

    [Theory]
    [InlineData(7)]
    [InlineData(100)]
    public void Create_WithPartySizeAboveMaximum_Throws(int partySize)
    {
        var exception = Assert.Throws<DomainValidationException>(() =>
            Booking.Create(Guid.NewGuid(), "renter@example.com", partySize, Now));

        Assert.Equal("invalid_party_size", exception.Code);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-an-email")]
    [InlineData("Jane Doe <jane@example.com>")]
    public void Create_WithInvalidEmail_Throws(string email)
    {
        var exception = Assert.Throws<DomainValidationException>(() =>
            Booking.Create(Guid.NewGuid(), email, 1, Now));

        Assert.Equal("invalid_email", exception.Code);
    }

    [Fact]
    public void Create_WithEmptySlotId_Throws()
    {
        var exception = Assert.Throws<DomainValidationException>(() =>
            Booking.Create(Guid.Empty, "renter@example.com", 1, Now));

        Assert.Equal("slot_id_required", exception.Code);
    }

    [Fact]
    public void CreateInitialHistory_HasNoPreviousStatus()
    {
        var bookingId = Guid.NewGuid();

        var history = BookingHistory.CreateInitial(bookingId, BookingActor.Renter, Now);

        Assert.Equal(bookingId, history.BookingId);
        Assert.Null(history.PreviousStatus);
        Assert.Equal(BookingStatus.Confirmed, history.NewStatus);
        Assert.Equal("renter", history.Actor);
        Assert.Null(history.Reason);
    }

    [Fact]
    public void CreateTransitionHistory_RecordsActorAndReason()
    {
        var bookingId = Guid.NewGuid();

        var history = BookingHistory.CreateTransition(
            bookingId,
            BookingStatus.Confirmed,
            BookingStatus.Cancelled,
            BookingActor.Owner,
            "  Schedule changed  ",
            Now);

        Assert.Equal(BookingStatus.Confirmed, history.PreviousStatus);
        Assert.Equal(BookingStatus.Cancelled, history.NewStatus);
        Assert.Equal("owner", history.Actor);
        Assert.Equal("Schedule changed", history.Reason);
    }
}
