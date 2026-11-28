using PropertyShowingBooking.Domain.Common;
using PropertyShowingBooking.Domain.ShowingSlots;

namespace PropertyShowingBooking.UnitTests;

public sealed class ShowingSlotTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static ShowingSlot CreateValidSlot(int capacity = 10) =>
        ShowingSlot.Create("property-001", Now.AddDays(1), 60, capacity, Now);

    [Fact]
    public void Create_WithValidData_SetsExpectedValues()
    {
        var slot = CreateValidSlot();

        Assert.NotEqual(Guid.Empty, slot.Id);
        Assert.Equal("property-001", slot.PropertyId);
        Assert.Equal(Now.AddDays(1), slot.StartsAt);
        Assert.Equal(60, slot.DurationMinutes);
        Assert.Equal(10, slot.Capacity);
        Assert.Equal(0, slot.BookedSeats);
        Assert.Equal(10, slot.SeatsRemaining);
    }

    [Fact]
    public void Create_WithPastStart_Throws()
    {
        var exception = Assert.Throws<DomainValidationException>(() =>
            ShowingSlot.Create("property-001", Now.AddMinutes(-1), 60, 10, Now));

        Assert.Equal("starts_at_in_past", exception.Code);
    }

    [Fact]
    public void Create_WithStartEqualToNow_Throws()
    {
        var exception = Assert.Throws<DomainValidationException>(() =>
            ShowingSlot.Create("property-001", Now, 60, 10, Now));

        Assert.Equal("starts_at_in_past", exception.Code);
    }

    [Theory]
    [InlineData(14)]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_WithDurationBelowMinimum_Throws(int durationMinutes)
    {
        var exception = Assert.Throws<DomainValidationException>(() =>
            ShowingSlot.Create("property-001", Now.AddDays(1), durationMinutes, 10, Now));

        Assert.Equal("invalid_duration", exception.Code);
    }

    [Theory]
    [InlineData(121)]
    [InlineData(500)]
    public void Create_WithDurationAboveMaximum_Throws(int durationMinutes)
    {
        var exception = Assert.Throws<DomainValidationException>(() =>
            ShowingSlot.Create("property-001", Now.AddDays(1), durationMinutes, 10, Now));

        Assert.Equal("invalid_duration", exception.Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_WithCapacityBelowMinimum_Throws(int capacity)
    {
        var exception = Assert.Throws<DomainValidationException>(() =>
            ShowingSlot.Create("property-001", Now.AddDays(1), 60, capacity, Now));

        Assert.Equal("invalid_capacity", exception.Code);
    }

    [Theory]
    [InlineData(21)]
    [InlineData(100)]
    public void Create_WithCapacityAboveMaximum_Throws(int capacity)
    {
        var exception = Assert.Throws<DomainValidationException>(() =>
            ShowingSlot.Create("property-001", Now.AddDays(1), 60, capacity, Now));

        Assert.Equal("invalid_capacity", exception.Code);
    }

    [Fact]
    public void Create_WithEmptyPropertyId_Throws()
    {
        var exception = Assert.Throws<DomainValidationException>(() =>
            ShowingSlot.Create("   ", Now.AddDays(1), 60, 10, Now));

        Assert.Equal("property_id_required", exception.Code);
    }

    [Fact]
    public void ReserveSeats_WithinCapacity_IncrementsBookedSeats()
    {
        var slot = CreateValidSlot();

        slot.ReserveSeats(4, Now);
        slot.ReserveSeats(6, Now);

        Assert.Equal(10, slot.BookedSeats);
        Assert.Equal(0, slot.SeatsRemaining);
    }

    [Fact]
    public void ReserveSeats_ExceedingCapacity_ThrowsConflict()
    {
        var slot = CreateValidSlot(capacity: 5);

        var exception = Assert.Throws<ConflictException>(() => slot.ReserveSeats(6, Now));

        Assert.Equal("slot_capacity_exceeded", exception.Code);
        Assert.Equal(0, slot.BookedSeats);
    }

    [Fact]
    public void ReserveSeats_AfterSlotStarted_ThrowsConflict()
    {
        var slot = CreateValidSlot();

        var exception = Assert.Throws<ConflictException>(() =>
            slot.ReserveSeats(1, Now.AddDays(2)));

        Assert.Equal("slot_started", exception.Code);
    }

    [Fact]
    public void ReleaseSeats_NeverGoesBelowZero()
    {
        var slot = CreateValidSlot();

        slot.ReleaseSeats(5, Now);

        Assert.Equal(0, slot.BookedSeats);
    }

    [Fact]
    public void ReleaseSeats_AfterReservation_FreesSeats()
    {
        var slot = CreateValidSlot();
        slot.ReserveSeats(7, Now);

        slot.ReleaseSeats(3, Now);

        Assert.Equal(4, slot.BookedSeats);
        Assert.Equal(6, slot.SeatsRemaining);
    }
}
