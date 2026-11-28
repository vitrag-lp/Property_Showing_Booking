using System.Net;
using System.Net.Http.Json;
using PropertyShowingBooking.Application.Contracts;

namespace PropertyShowingBooking.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class BookingEndpointTests
{
    private readonly ApiFactory _factory;

    public BookingEndpointTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task CreateBooking_Returns201ConfirmedAndInitialHistory()
    {
        using var client = _factory.CreateClient();
        var slot = await client.CreateSlotAsync(capacity: 10);
        var email = TestData.Email();

        var response = await client.BookAsync(slot.Id, email, partySize: 3);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var booking = await response.ReadBookingAsync();
        Assert.Equal(slot.Id, booking.SlotId);
        Assert.Equal(email, booking.RenterEmail);
        Assert.Equal(3, booking.PartySize);
        Assert.Equal("Confirmed", booking.Status);

        var state = await _factory.GetSlotStateAsync(slot.Id);
        Assert.Equal(3, state.BookedSeats);

        var history = await client.GetFromJsonAsync<IReadOnlyList<BookingHistoryResponse>>(
            $"/api/v1/bookings/{booking.Id}/history");

        Assert.NotNull(history);
        var entry = Assert.Single(history);
        Assert.Null(entry.PreviousStatus);
        Assert.Equal("Confirmed", entry.NewStatus);
        Assert.Equal("renter", entry.Actor);
    }

    [Fact]
    public async Task CreateBooking_ForUnknownSlot_Returns404()
    {
        using var client = _factory.CreateClient();

        var response = await client.BookAsync(Guid.NewGuid(), partySize: 1);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("slot_not_found", await response.GetProblemCodeAsync());
    }

    [Fact]
    public async Task CreateBooking_AfterSlotStarted_Returns409()
    {
        using var client = _factory.CreateClient();
        var slot = await client.CreateSlotAsync();
        await _factory.SetSlotStartsAtAsync(slot.Id, DateTimeOffset.UtcNow.AddMinutes(-5));

        var response = await client.BookAsync(slot.Id, partySize: 1);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("slot_started", await response.GetProblemCodeAsync());
    }

    [Fact]
    public async Task CreateBooking_WhenInsufficientSeats_Returns409()
    {
        using var client = _factory.CreateClient();
        var slot = await client.CreateSlotAsync(capacity: 2);

        var response = await client.BookAsync(slot.Id, partySize: 3);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("slot_capacity_exceeded", await response.GetProblemCodeAsync());
        Assert.Equal(0, (await _factory.GetSlotStateAsync(slot.Id)).BookedSeats);
    }

    [Fact]
    public async Task CreateBooking_WhenSlotIsFull_Returns409()
    {
        using var client = _factory.CreateClient();
        var slot = await client.CreateSlotAsync(capacity: 1);
        await client.BookSuccessfullyAsync(slot.Id, partySize: 1);

        var response = await client.BookAsync(slot.Id, partySize: 1);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("slot_capacity_exceeded", await response.GetProblemCodeAsync());
        Assert.Equal(1, (await _factory.GetSlotStateAsync(slot.Id)).BookedSeats);
    }

    [Fact]
    public async Task CreateBooking_DuplicateActiveBooking_Returns409_IgnoringEmailCase()
    {
        using var client = _factory.CreateClient();
        var slot = await client.CreateSlotAsync(capacity: 10);
        var email = TestData.Email();
        await client.BookSuccessfullyAsync(slot.Id, email, partySize: 1);

        var response = await client.BookAsync(slot.Id, email.ToUpperInvariant(), partySize: 1);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("duplicate_active_booking", await response.GetProblemCodeAsync());
        Assert.Equal(1, (await _factory.GetSlotStateAsync(slot.Id)).BookedSeats);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    public async Task CreateBooking_WithInvalidPartySize_Returns400(int partySize)
    {
        using var client = _factory.CreateClient();
        var slot = await client.CreateSlotAsync();

        var response = await client.BookAsync(slot.Id, partySize: partySize);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-email")]
    public async Task CreateBooking_WithInvalidEmail_Returns400(string email)
    {
        using var client = _factory.CreateClient();
        var slot = await client.CreateSlotAsync();

        var response = await client.BookAsync(slot.Id, email, partySize: 1);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateBooking_AfterCancellation_SucceedsAndReusesSeat()
    {
        using var client = _factory.CreateClient();
        var slot = await client.CreateSlotAsync(capacity: 2);
        var email = TestData.Email();
        var booking = await client.BookSuccessfullyAsync(slot.Id, email, partySize: 2);

        var cancel = await client.TransitionAsync(booking.Id, "Cancelled", "Schedule changed", "renter");
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        Assert.Equal(0, (await _factory.GetSlotStateAsync(slot.Id)).BookedSeats);

        var rebook = await client.BookAsync(slot.Id, email, partySize: 2);

        Assert.Equal(HttpStatusCode.Created, rebook.StatusCode);
        Assert.Equal(2, (await _factory.GetSlotStateAsync(slot.Id)).BookedSeats);
    }

    [Fact]
    public async Task CreateBooking_WithIdempotencyKey_ReplaysOriginalResponse()
    {
        using var client = _factory.CreateClient();
        var slot = await client.CreateSlotAsync(capacity: 10);
        var key = Guid.NewGuid().ToString("N");
        var email = TestData.Email();

        var first = await client.BookAsync(slot.Id, email, partySize: 2, idempotencyKey: key);
        var second = await client.BookAsync(slot.Id, email, partySize: 2, idempotencyKey: key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal("false", first.Headers.GetValues("Idempotency-Replayed").Single());
        Assert.Equal("true", second.Headers.GetValues("Idempotency-Replayed").Single());

        var firstBooking = await first.ReadBookingAsync();
        var secondBooking = await second.ReadBookingAsync();
        Assert.Equal(firstBooking.Id, secondBooking.Id);
        Assert.Equal(2, (await _factory.GetSlotStateAsync(slot.Id)).BookedSeats);
        Assert.Equal(1, await _factory.GetBookingCountAsync(slot.Id));
    }

    [Fact]
    public async Task CreateBooking_WithReusedIdempotencyKeyAndDifferentPayload_Returns409()
    {
        using var client = _factory.CreateClient();
        var slot = await client.CreateSlotAsync(capacity: 10);
        var key = Guid.NewGuid().ToString("N");
        var email = TestData.Email();

        await client.BookSuccessfullyAsync(slot.Id, email, partySize: 1, idempotencyKey: key);

        var response = await client.BookAsync(slot.Id, email, partySize: 2, idempotencyKey: key);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("idempotency_key_reuse", await response.GetProblemCodeAsync());
        Assert.Equal(1, await _factory.GetBookingCountAsync(slot.Id));
        Assert.Equal(1, (await _factory.GetSlotStateAsync(slot.Id)).BookedSeats);
    }
}
