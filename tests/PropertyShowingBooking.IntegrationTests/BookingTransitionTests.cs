using System.Net;
using System.Net.Http.Json;
using PropertyShowingBooking.Application.Contracts;

namespace PropertyShowingBooking.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class BookingTransitionTests
{
    private readonly ApiFactory _factory;

    public BookingTransitionTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task CancelByRenter_FreesSeatsAndWritesHistory()
    {
        using var client = _factory.CreateClient();
        var (slot, booking) = await CreateBookedSlotAsync(client, capacity: 10, partySize: 3);

        var response = await client.TransitionAsync(booking.Id, "Cancelled", "Schedule changed", "renter");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cancelled = await response.ReadBookingAsync();
        Assert.Equal("Cancelled", cancelled.Status);
        Assert.Equal(0, (await _factory.GetSlotStateAsync(slot.Id)).BookedSeats);

        var history = await client.GetFromJsonAsync<IReadOnlyList<BookingHistoryResponse>>(
            $"/api/v1/bookings/{booking.Id}/history");

        Assert.NotNull(history);
        Assert.Equal(2, history.Count);
        Assert.Null(history[0].PreviousStatus);
        Assert.Equal("Confirmed", history[0].NewStatus);
        Assert.Equal("Confirmed", history[1].PreviousStatus);
        Assert.Equal("Cancelled", history[1].NewStatus);
        Assert.Equal("renter", history[1].Actor);
        Assert.Equal("Schedule changed", history[1].Reason);
        Assert.True(history[0].Timestamp <= history[1].Timestamp);
    }

    [Fact]
    public async Task CancelByOwner_IsAllowed()
    {
        using var client = _factory.CreateClient();
        var (_, booking) = await CreateBookedSlotAsync(client);

        var response = await client.TransitionAsync(booking.Id, "Cancelled", "Owner cancelled", "owner");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Cancelled", (await response.ReadBookingAsync()).Status);
    }

    [Fact]
    public async Task CancelAfterSlotStart_IsRejected()
    {
        using var client = _factory.CreateClient();
        var (slot, booking) = await CreateBookedSlotAsync(client);
        await _factory.SetSlotStartsAtAsync(slot.Id, DateTimeOffset.UtcNow.AddMinutes(-5));

        var response = await client.TransitionAsync(booking.Id, "Cancelled", "Too late", "renter");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("cancellation_window_closed", await response.GetProblemCodeAsync());
        Assert.Equal(2, (await _factory.GetSlotStateAsync(slot.Id)).BookedSeats);
    }

    [Fact]
    public async Task CancellationWithoutReason_Returns400()
    {
        using var client = _factory.CreateClient();
        var (_, booking) = await CreateBookedSlotAsync(client);

        var response = await client.TransitionAsync(booking.Id, "Cancelled", reason: null, actor: "renter");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AttendBeforeSlotStart_IsRejected()
    {
        using var client = _factory.CreateClient();
        var (_, booking) = await CreateBookedSlotAsync(client);

        var response = await client.TransitionAsync(booking.Id, "Attended", actor: "owner");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("slot_not_started", await response.GetProblemCodeAsync());
    }

    [Fact]
    public async Task AttendByOwnerAfterSlotStart_IsAllowed()
    {
        using var client = _factory.CreateClient();
        var (slot, booking) = await CreateBookedSlotAsync(client);
        await _factory.SetSlotStartsAtAsync(slot.Id, DateTimeOffset.UtcNow.AddMinutes(-5));

        var response = await client.TransitionAsync(booking.Id, "Attended", actor: "owner");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Attended", (await response.ReadBookingAsync()).Status);
        Assert.Equal(2, (await _factory.GetSlotStateAsync(slot.Id)).BookedSeats);
    }

    [Fact]
    public async Task RenterCannotMarkAttended()
    {
        using var client = _factory.CreateClient();
        var (slot, booking) = await CreateBookedSlotAsync(client);
        await _factory.SetSlotStartsAtAsync(slot.Id, DateTimeOffset.UtcNow.AddMinutes(-5));

        var response = await client.TransitionAsync(booking.Id, "Attended", actor: "renter");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("actor_not_allowed", await response.GetProblemCodeAsync());
    }

    [Fact]
    public async Task NoShowByOwnerAfterSlotStart_IsAllowed()
    {
        using var client = _factory.CreateClient();
        var (slot, booking) = await CreateBookedSlotAsync(client);
        await _factory.SetSlotStartsAtAsync(slot.Id, DateTimeOffset.UtcNow.AddMinutes(-5));

        var response = await client.TransitionAsync(booking.Id, "NoShow", actor: "owner");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("NoShow", (await response.ReadBookingAsync()).Status);
    }

    [Fact]
    public async Task RenterCannotMarkNoShow()
    {
        using var client = _factory.CreateClient();
        var (slot, booking) = await CreateBookedSlotAsync(client);
        await _factory.SetSlotStartsAtAsync(slot.Id, DateTimeOffset.UtcNow.AddMinutes(-5));

        var response = await client.TransitionAsync(booking.Id, "NoShow", actor: "renter");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("actor_not_allowed", await response.GetProblemCodeAsync());
    }

    [Fact]
    public async Task FinalState_CannotTransitionAgain()
    {
        using var client = _factory.CreateClient();
        var (_, booking) = await CreateBookedSlotAsync(client);

        var first = await client.TransitionAsync(booking.Id, "Cancelled", "First", "renter");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var second = await client.TransitionAsync(booking.Id, "Cancelled", "Second", "renter");

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("booking_final_state", await second.GetProblemCodeAsync());
    }

    [Fact]
    public async Task Transition_ForUnknownBooking_Returns404()
    {
        using var client = _factory.CreateClient();

        var response = await client.TransitionAsync(Guid.NewGuid(), "Cancelled", "reason", "renter");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("booking_not_found", await response.GetProblemCodeAsync());
    }

    private static async Task<(SlotResponse Slot, BookingResponse Booking)> CreateBookedSlotAsync(
        HttpClient client,
        int capacity = 10,
        int partySize = 2)
    {
        var slot = await client.CreateSlotAsync(capacity: capacity);
        var booking = await client.BookSuccessfullyAsync(slot.Id, partySize: partySize);
        return (slot, booking);
    }
}
