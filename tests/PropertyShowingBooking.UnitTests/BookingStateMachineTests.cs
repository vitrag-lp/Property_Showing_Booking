using PropertyShowingBooking.Domain.Bookings;

namespace PropertyShowingBooking.UnitTests;

public sealed class BookingStateMachineTests
{
    private static readonly DateTimeOffset StartsAt = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset BeforeStart = StartsAt.AddMinutes(-1);
    private static readonly DateTimeOffset AfterStart = StartsAt.AddMinutes(1);

    private static TransitionDecision Evaluate(
        BookingStatus current,
        BookingStatus target,
        BookingActor actor,
        DateTimeOffset now,
        string? reason = "Schedule changed") =>
        BookingStateMachine.Evaluate(current, target, actor, StartsAt, now, reason);

    [Fact]
    public void Confirmed_To_Cancelled_ByRenter_BeforeStart_IsAllowed()
    {
        var decision = Evaluate(BookingStatus.Confirmed, BookingStatus.Cancelled, BookingActor.Renter, BeforeStart);

        Assert.True(decision.IsAllowed);
    }

    [Fact]
    public void Confirmed_To_Cancelled_ByOwner_BeforeStart_IsAllowed()
    {
        var decision = Evaluate(BookingStatus.Confirmed, BookingStatus.Cancelled, BookingActor.Owner, BeforeStart);

        Assert.True(decision.IsAllowed);
    }

    [Fact]
    public void Cancellation_AfterSlotStart_IsRejected()
    {
        var decision = Evaluate(BookingStatus.Confirmed, BookingStatus.Cancelled, BookingActor.Renter, AfterStart);

        Assert.False(decision.IsAllowed);
        Assert.Equal("cancellation_window_closed", decision.ErrorCode);
    }

    [Fact]
    public void Confirmed_To_Attended_ByOwner_AfterStart_IsAllowed()
    {
        var decision = Evaluate(BookingStatus.Confirmed, BookingStatus.Attended, BookingActor.Owner, AfterStart, null);

        Assert.True(decision.IsAllowed);
    }

    [Fact]
    public void Attended_BeforeSlotStart_IsRejected()
    {
        var decision = Evaluate(BookingStatus.Confirmed, BookingStatus.Attended, BookingActor.Owner, BeforeStart, null);

        Assert.False(decision.IsAllowed);
        Assert.Equal("slot_not_started", decision.ErrorCode);
    }

    [Fact]
    public void Confirmed_To_NoShow_ByOwner_AfterStart_IsAllowed()
    {
        var decision = Evaluate(BookingStatus.Confirmed, BookingStatus.NoShow, BookingActor.Owner, AfterStart, null);

        Assert.True(decision.IsAllowed);
    }

    [Fact]
    public void NoShow_BeforeSlotStart_IsRejected()
    {
        var decision = Evaluate(BookingStatus.Confirmed, BookingStatus.NoShow, BookingActor.Owner, BeforeStart, null);

        Assert.False(decision.IsAllowed);
        Assert.Equal("slot_not_started", decision.ErrorCode);
    }

    [Theory]
    [InlineData(BookingStatus.Attended)]
    [InlineData(BookingStatus.NoShow)]
    public void Renter_Cannot_Mark_Attended_Or_NoShow(BookingStatus target)
    {
        var decision = Evaluate(BookingStatus.Confirmed, target, BookingActor.Renter, AfterStart, null);

        Assert.False(decision.IsAllowed);
        Assert.Equal("actor_not_allowed", decision.ErrorCode);
    }

    [Theory]
    [InlineData(BookingStatus.Cancelled)]
    [InlineData(BookingStatus.Attended)]
    [InlineData(BookingStatus.NoShow)]
    public void Final_States_Cannot_Transition(BookingStatus finalState)
    {
        var decision = Evaluate(finalState, BookingStatus.Cancelled, BookingActor.Owner, BeforeStart);

        Assert.False(decision.IsAllowed);
        Assert.Equal("booking_final_state", decision.ErrorCode);
    }

    [Fact]
    public void Cancellation_Requires_Reason()
    {
        var decision = Evaluate(BookingStatus.Confirmed, BookingStatus.Cancelled, BookingActor.Renter, BeforeStart, "   ");

        Assert.False(decision.IsAllowed);
        Assert.Equal("reason_required", decision.ErrorCode);
    }

    [Fact]
    public void Cancellation_WithTooLongReason_IsRejected()
    {
        var decision = Evaluate(
            BookingStatus.Confirmed,
            BookingStatus.Cancelled,
            BookingActor.Renter,
            BeforeStart,
            new string('x', BookingStateMachine.MaxReasonLength + 1));

        Assert.False(decision.IsAllowed);
        Assert.Equal("reason_too_long", decision.ErrorCode);
    }

    [Fact]
    public void Confirmed_To_Confirmed_IsRejected()
    {
        var decision = Evaluate(BookingStatus.Confirmed, BookingStatus.Confirmed, BookingActor.Owner, AfterStart);

        Assert.False(decision.IsAllowed);
        Assert.Equal("invalid_target_status", decision.ErrorCode);
    }

    [Fact]
    public void SystemActor_Cannot_Cancel()
    {
        var decision = Evaluate(BookingStatus.Confirmed, BookingStatus.Cancelled, BookingActor.System, BeforeStart);

        Assert.False(decision.IsAllowed);
        Assert.Equal("actor_not_allowed", decision.ErrorCode);
    }
}
