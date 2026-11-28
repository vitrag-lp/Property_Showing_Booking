using PropertyShowingBooking.Application.Contracts;
using PropertyShowingBooking.Application.Validation;

namespace PropertyShowingBooking.UnitTests;

public sealed class ValidatorTests
{
    private static readonly DateTimeOffset Future = DateTimeOffset.UtcNow.AddDays(1);
    private static readonly DateTimeOffset Past = DateTimeOffset.UtcNow.AddDays(-1);

    [Fact]
    public void CreateSlot_WithValidRequest_IsValid()
    {
        var validator = new CreateSlotRequestValidator(TimeProvider.System);

        var result = validator.Validate(new CreateSlotRequest("property-001", Future, 60, 10));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void CreateSlot_WithPastStart_IsInvalid()
    {
        var validator = new CreateSlotRequestValidator(TimeProvider.System);

        var result = validator.Validate(new CreateSlotRequest("property-001", Past, 60, 10));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(CreateSlotRequest.StartsAt));
    }

    [Theory]
    [InlineData(14)]
    [InlineData(121)]
    public void CreateSlot_WithOutOfRangeDuration_IsInvalid(int durationMinutes)
    {
        var validator = new CreateSlotRequestValidator(TimeProvider.System);

        var result = validator.Validate(new CreateSlotRequest("property-001", Future, durationMinutes, 10));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(CreateSlotRequest.DurationMinutes));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(21)]
    public void CreateSlot_WithOutOfRangeCapacity_IsInvalid(int capacity)
    {
        var validator = new CreateSlotRequestValidator(TimeProvider.System);

        var result = validator.Validate(new CreateSlotRequest("property-001", Future, 60, capacity));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(CreateSlotRequest.Capacity));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    public void CreateBooking_WithOutOfRangePartySize_IsInvalid(int partySize)
    {
        var validator = new CreateBookingRequestValidator();

        var result = validator.Validate(new CreateBookingRequest("renter@example.com", partySize));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(CreateBookingRequest.PartySize));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-email")]
    [InlineData("Jane <jane@example.com>")]
    public void CreateBooking_WithInvalidEmail_IsInvalid(string email)
    {
        var validator = new CreateBookingRequestValidator();

        var result = validator.Validate(new CreateBookingRequest(email, 1));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(CreateBookingRequest.RenterEmail));
    }

    [Fact]
    public void CreateBooking_WithValidRequest_IsValid()
    {
        var validator = new CreateBookingRequestValidator();

        var result = validator.Validate(new CreateBookingRequest("renter@example.com", 3));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void Transition_WithValidCancellation_IsValid()
    {
        var validator = new TransitionBookingRequestValidator();

        var result = validator.Validate(new TransitionBookingRequest("Cancelled", "Schedule changed", "renter"));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void Transition_CancellationWithoutReason_IsInvalid()
    {
        var validator = new TransitionBookingRequestValidator();

        var result = validator.Validate(new TransitionBookingRequest("Cancelled", null, "renter"));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(TransitionBookingRequest.Reason));
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("")]
    public void Transition_WithInvalidActor_IsInvalid(string actor)
    {
        var validator = new TransitionBookingRequestValidator();

        var result = validator.Validate(new TransitionBookingRequest("Cancelled", "reason", actor));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(TransitionBookingRequest.Actor));
    }

    [Theory]
    [InlineData("Confirmed")]
    [InlineData("Unknown")]
    public void Transition_WithInvalidTarget_IsInvalid(string target)
    {
        var validator = new TransitionBookingRequestValidator();

        var result = validator.Validate(new TransitionBookingRequest(target, "reason", "owner"));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(TransitionBookingRequest.To));
    }

    [Fact]
    public void ListSlots_WithValidQuery_IsValid()
    {
        var validator = new ListSlotsQueryValidator();

        var result = validator.Validate(new ListSlotsQuery
        {
            PropertyId = "property-001",
            From = Future,
            To = Future.AddDays(1),
            Page = 1,
            PageSize = 20
        });

        Assert.True(result.IsValid);
    }

    [Fact]
    public void ListSlots_WithPageSizeAboveMaximum_IsInvalid()
    {
        var validator = new ListSlotsQueryValidator();

        var result = validator.Validate(new ListSlotsQuery { PageSize = 101 });

        Assert.False(result.IsValid);
    }

    [Fact]
    public void ListSlots_WithPageBelowOne_IsInvalid()
    {
        var validator = new ListSlotsQueryValidator();

        var result = validator.Validate(new ListSlotsQuery { Page = 0 });

        Assert.False(result.IsValid);
    }

    [Fact]
    public void ListSlots_WithFromAfterTo_IsInvalid()
    {
        var validator = new ListSlotsQueryValidator();

        var result = validator.Validate(new ListSlotsQuery { From = Future.AddDays(1), To = Future });

        Assert.False(result.IsValid);
    }
}
