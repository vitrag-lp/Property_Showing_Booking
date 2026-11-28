using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using PropertyShowingBooking.Application.Contracts;

namespace PropertyShowingBooking.IntegrationTests;

internal static class TestData
{
    public static string PropertyId() => $"property-{Guid.NewGuid():N}";

    public static string Email() => $"renter-{Guid.NewGuid():N}@example.com";

    public static async Task<SlotResponse> CreateSlotAsync(
        this HttpClient client,
        string? propertyId = null,
        DateTimeOffset? startsAt = null,
        int durationMinutes = 60,
        int capacity = 10)
    {
        var response = await client.PostAsJsonAsync("/api/v1/slots", new
        {
            propertyId = propertyId ?? PropertyId(),
            startsAt = startsAt ?? DateTimeOffset.UtcNow.AddDays(1),
            durationMinutes,
            capacity
        });

        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<SlotResponse>())!;
    }

    public static Task<HttpResponseMessage> BookAsync(
        this HttpClient client,
        Guid slotId,
        string? email = null,
        int partySize = 1,
        string? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/slots/{slotId}/bookings")
        {
            Content = JsonContent.Create(new
            {
                renterEmail = email ?? Email(),
                partySize
            })
        };

        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        return client.SendAsync(request);
    }

    public static async Task<BookingResponse> BookSuccessfullyAsync(
        this HttpClient client,
        Guid slotId,
        string? email = null,
        int partySize = 1,
        string? idempotencyKey = null)
    {
        var response = await client.BookAsync(slotId, email, partySize, idempotencyKey);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<BookingResponse>())!;
    }

    public static Task<HttpResponseMessage> TransitionAsync(
        this HttpClient client,
        Guid bookingId,
        string to,
        string? reason = null,
        string actor = "renter")
    {
        return client.PostAsJsonAsync($"/api/v1/bookings/{bookingId}/transitions", new
        {
            to,
            reason,
            actor
        });
    }

    public static async Task<BookingResponse> ReadBookingAsync(this HttpResponseMessage response)
    {
        return (await response.Content.ReadFromJsonAsync<BookingResponse>())!;
    }

    public static async Task<SlotResponse> ReadSlotAsync(this HttpResponseMessage response)
    {
        return (await response.Content.ReadFromJsonAsync<SlotResponse>())!;
    }
}


internal static class ProblemDetailsExtensions
{
    public static async Task<string?> GetProblemCodeAsync(this HttpResponseMessage response)
    {
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        return problem is not null
               && problem.Extensions.TryGetValue("code", out var code)
            ? code?.ToString()
            : null;
    }
}
