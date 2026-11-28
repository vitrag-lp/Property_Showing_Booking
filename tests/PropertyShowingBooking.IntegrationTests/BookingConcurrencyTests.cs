using System.Net;
using System.Net.Http.Json;
using PropertyShowingBooking.Application.Contracts;
using PropertyShowingBooking.Domain.Bookings;

namespace PropertyShowingBooking.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class BookingConcurrencyTests
{
    private readonly ApiFactory _factory;

    public BookingConcurrencyTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task ConcurrentBookings_ForLastSeats_NeverOversell()
    {
        using var client = _factory.CreateClient();
        var slot = await client.CreateSlotAsync(capacity: 10);

        var emails = Enumerable.Range(0, 20).Select(_ => TestData.Email()).ToArray();
        var responses = await Task.WhenAll(
            emails.Select(email => client.BookAsync(slot.Id, email, partySize: 1)));

        var created = responses.Count(response => response.StatusCode == HttpStatusCode.Created);
        var conflicts = responses.Count(response => response.StatusCode == HttpStatusCode.Conflict);

        Assert.Equal(10, created);
        Assert.Equal(10, conflicts);
        Assert.All(responses, response => Assert.True(
            response.StatusCode is HttpStatusCode.Created or HttpStatusCode.Conflict));

        var state = await _factory.GetSlotStateAsync(slot.Id);
        Assert.Equal(10, state.Capacity);
        Assert.Equal(10, state.BookedSeats);

        var active = await _factory.GetActiveBookingSummaryAsync(slot.Id);
        Assert.Equal(10, active.Count);
        Assert.Equal(10, active.Seats);
        Assert.Equal(10, await _factory.GetBookingCountAsync(slot.Id));
    }

    [Fact]
    public async Task ConcurrentBookings_WithPartySizes_RespectCapacityExactly()
    {
        using var client = _factory.CreateClient();
        var slot = await client.CreateSlotAsync(capacity: 10);

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 10).Select(_ =>
                client.BookAsync(slot.Id, TestData.Email(), partySize: 2)));

        var created = responses.Count(response => response.StatusCode == HttpStatusCode.Created);
        Assert.Equal(5, created);

        var state = await _factory.GetSlotStateAsync(slot.Id);
        Assert.Equal(10, state.BookedSeats);
        Assert.True(state.BookedSeats <= state.Capacity);

        var active = await _factory.GetActiveBookingSummaryAsync(slot.Id);
        Assert.Equal(state.BookedSeats, active.Seats);
    }

    [Fact]
    public async Task ConcurrentDuplicateBookings_CreateOnlyOneActiveBooking()
    {
        using var client = _factory.CreateClient();
        var slot = await client.CreateSlotAsync(capacity: 10);
        var email = TestData.Email();

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 10).Select(_ => client.BookAsync(slot.Id, email, partySize: 1)));

        var created = responses.Count(response => response.StatusCode == HttpStatusCode.Created);
        var conflicts = responses.Count(response => response.StatusCode == HttpStatusCode.Conflict);

        Assert.Equal(1, created);
        Assert.Equal(9, conflicts);
        Assert.Equal(1, await _factory.GetBookingCountAsync(slot.Id));
        Assert.Equal(1, (await _factory.GetSlotStateAsync(slot.Id)).BookedSeats);

        var active = await _factory.GetActiveBookingSummaryAsync(slot.Id);
        Assert.Equal(1, active.Count);
        Assert.Equal(1, active.Seats);
    }

    [Fact]
    public async Task ConcurrentCancellationAndBooking_KeepsCountersConsistent()
    {
        using var client = _factory.CreateClient();

        for (var iteration = 0; iteration < 5; iteration++)
        {
            var slot = await client.CreateSlotAsync(capacity: 2);
            var existing = await client.BookSuccessfullyAsync(slot.Id, partySize: 2);

            var cancellationTask = client.TransitionAsync(
                existing.Id,
                "Cancelled",
                "Schedule changed",
                "renter");
            var newBookingTask = client.BookAsync(slot.Id, TestData.Email(), partySize: 1);

            await Task.WhenAll(cancellationTask, newBookingTask);

            var cancellation = await cancellationTask;
            var newBooking = await newBookingTask;

            Assert.Equal(HttpStatusCode.OK, cancellation.StatusCode);

            var state = await _factory.GetSlotStateAsync(slot.Id);
            var active = await _factory.GetActiveBookingSummaryAsync(slot.Id);

            Assert.True(state.BookedSeats <= state.Capacity);
            Assert.Equal(state.BookedSeats, active.Seats);
            Assert.Equal(BookingStatus.Cancelled, await _factory.GetBookingStatusAsync(existing.Id));

            if (newBooking.StatusCode == HttpStatusCode.Created)
            {
                Assert.Equal(1, state.BookedSeats);
                Assert.Equal(1, active.Count);
            }
            else
            {
                Assert.Equal(HttpStatusCode.Conflict, newBooking.StatusCode);
                Assert.Equal(0, state.BookedSeats);
                Assert.Equal(0, active.Count);
            }
        }
    }

    [Fact]
    public async Task ConcurrentIdempotentBookings_CreateExactlyOneBooking()
    {
        using var client = _factory.CreateClient();
        var slot = await client.CreateSlotAsync(capacity: 10);
        var key = Guid.NewGuid().ToString("N");
        var email = TestData.Email();

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 10).Select(_ =>
                client.BookAsync(slot.Id, email, partySize: 1, idempotencyKey: key)));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));

        var bookings = await Task.WhenAll(
            responses.Select(response => response.Content.ReadFromJsonAsync<BookingResponse>()));

        var distinctIds = bookings.Select(booking => booking!.Id).Distinct().ToArray();
        Assert.Single(distinctIds);

        Assert.Equal(1, await _factory.GetBookingCountAsync(slot.Id));
        Assert.Equal(1, (await _factory.GetSlotStateAsync(slot.Id)).BookedSeats);
    }
}
