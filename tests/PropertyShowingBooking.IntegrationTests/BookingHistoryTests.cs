using System.Net;
using System.Net.Http.Json;
using PropertyShowingBooking.Application.Contracts;

namespace PropertyShowingBooking.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class BookingHistoryTests
{
    private readonly ApiFactory _factory;

    public BookingHistoryTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task History_IsOrderedAscending_AndSurvivesCancellation()
    {
        using var client = _factory.CreateClient();
        var slot = await client.CreateSlotAsync(capacity: 5);
        var booking = await client.BookSuccessfullyAsync(slot.Id, partySize: 2);

        await client.TransitionAsync(booking.Id, "Cancelled", "Schedule changed", "renter");

        var firstRead = await client.GetFromJsonAsync<IReadOnlyList<BookingHistoryResponse>>(
            $"/api/v1/bookings/{booking.Id}/history");

        Assert.NotNull(firstRead);
        Assert.Equal(2, firstRead.Count);
        Assert.Equal("Confirmed", firstRead[0].NewStatus);
        Assert.Equal("Cancelled", firstRead[1].NewStatus);
        Assert.True(firstRead[0].Timestamp <= firstRead[1].Timestamp);

        Assert.Equal(2, await _factory.GetHistoryCountAsync(booking.Id));

        var secondRead = await client.GetFromJsonAsync<IReadOnlyList<BookingHistoryResponse>>(
            $"/api/v1/bookings/{booking.Id}/history");

        Assert.NotNull(secondRead);
        Assert.Equal(firstRead.Count, secondRead.Count);
    }

    [Fact]
    public async Task History_ForUnknownBooking_Returns404()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync($"/api/v1/bookings/{Guid.NewGuid()}/history");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("booking_not_found", await response.GetProblemCodeAsync());
    }
}
