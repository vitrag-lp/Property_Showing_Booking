using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using PropertyShowingBooking.Application.Contracts;

namespace PropertyShowingBooking.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class SlotEndpointTests
{
    private readonly ApiFactory _factory;

    public SlotEndpointTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task CreateSlot_Returns201AndPayload()
    {
        using var client = _factory.CreateClient();
        var propertyId = TestData.PropertyId();
        var startsAt = DateTimeOffset.UtcNow.AddDays(2);

        var response = await client.PostAsJsonAsync("/api/v1/slots", new
        {
            propertyId,
            startsAt,
            durationMinutes = 60,
            capacity = 10
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.Location);

        var slot = await response.ReadSlotAsync();
        Assert.Equal(propertyId, slot.PropertyId);
        Assert.Equal(10, slot.Capacity);
        Assert.Equal(0, slot.BookedSeats);
        Assert.Equal(10, slot.SeatsRemaining);
        Assert.Equal(60, slot.DurationMinutes);
    }

    [Theory]
    [InlineData(-1, 60, 10)]
    [InlineData(1, 14, 10)]
    [InlineData(1, 121, 10)]
    [InlineData(1, 60, 0)]
    [InlineData(1, 60, 21)]
    public async Task CreateSlot_WithInvalidInput_Returns400(
        int startOffsetDays,
        int durationMinutes,
        int capacity)
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/slots", new
        {
            propertyId = TestData.PropertyId(),
            startsAt = DateTimeOffset.UtcNow.AddDays(startOffsetDays),
            durationMinutes,
            capacity
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problem);
        Assert.NotEmpty(problem.Errors);
    }

    [Fact]
    public async Task CreateSlot_WithMissingPropertyId_Returns400()
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/slots", new
        {
            startsAt = DateTimeOffset.UtcNow.AddDays(1),
            durationMinutes = 60,
            capacity = 10
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateSlot_WithMalformedJson_Returns400()
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsync(
            "/api/v1/slots",
            new StringContent("{ not-json", System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ListSlots_FiltersOrdersAndPaginates()
    {
        using var client = _factory.CreateClient();
        var propertyId = TestData.PropertyId();
        var otherPropertyId = TestData.PropertyId();
        var now = DateTimeOffset.UtcNow;

        var third = await client.CreateSlotAsync(propertyId, now.AddDays(3));
        var first = await client.CreateSlotAsync(propertyId, now.AddDays(1));
        var second = await client.CreateSlotAsync(propertyId, now.AddDays(2));
        await client.CreateSlotAsync(otherPropertyId, now.AddDays(1));

        var from = Uri.EscapeDataString(now.ToString("O"));
        var to = Uri.EscapeDataString(now.AddDays(10).ToString("O"));

        var page1 = await client.GetFromJsonAsync<PagedResult<SlotResponse>>(
            $"/api/v1/slots?propertyId={propertyId}&from={from}&to={to}&page=1&pageSize=2");

        Assert.NotNull(page1);
        Assert.Equal(3, page1.TotalCount);
        Assert.Equal(2, page1.TotalPages);
        Assert.Equal(1, page1.Page);
        Assert.Equal(2, page1.PageSize);
        Assert.True(page1.HasNext);
        Assert.False(page1.HasPrevious);
        Assert.Equal(2, page1.Items.Count);
        Assert.Equal(first.Id, page1.Items[0].Id);
        Assert.Equal(second.Id, page1.Items[1].Id);

        var page2 = await client.GetFromJsonAsync<PagedResult<SlotResponse>>(
            $"/api/v1/slots?propertyId={propertyId}&from={from}&to={to}&page=2&pageSize=2");

        Assert.NotNull(page2);
        Assert.Single(page2.Items);
        Assert.Equal(third.Id, page2.Items[0].Id);
        Assert.False(page2.HasNext);
        Assert.True(page2.HasPrevious);
    }

    [Fact]
    public async Task ListSlots_ReflectsBookedSeatsAndCacheInvalidation()
    {
        using var client = _factory.CreateClient();
        var propertyId = TestData.PropertyId();
        var slot = await client.CreateSlotAsync(propertyId, DateTimeOffset.UtcNow.AddDays(1), capacity: 10);

        var before = await client.GetFromJsonAsync<PagedResult<SlotResponse>>(
            $"/api/v1/slots?propertyId={propertyId}");
        Assert.Equal(0, before!.Items.Single().BookedSeats);

        await client.BookSuccessfullyAsync(slot.Id, partySize: 3);

        var after = await client.GetFromJsonAsync<PagedResult<SlotResponse>>(
            $"/api/v1/slots?propertyId={propertyId}");

        var refreshed = after!.Items.Single();
        Assert.Equal(3, refreshed.BookedSeats);
        Assert.Equal(7, refreshed.SeatsRemaining);
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 101)]
    public async Task ListSlots_WithInvalidPagination_Returns400(int page, int pageSize)
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync($"/api/v1/slots?page={page}&pageSize={pageSize}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ListSlots_WithFromAfterTo_Returns400()
    {
        using var client = _factory.CreateClient();
        var now = DateTimeOffset.UtcNow;

        var from = Uri.EscapeDataString(now.AddDays(2).ToString("O"));
        var to = Uri.EscapeDataString(now.AddDays(1).ToString("O"));

        var response = await client.GetAsync($"/api/v1/slots?from={from}&to={to}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ListSlots_UsesDefaultPagination()
    {
        using var client = _factory.CreateClient();

        var page = await client.GetFromJsonAsync<PagedResult<SlotResponse>>("/api/v1/slots");

        Assert.NotNull(page);
        Assert.Equal(1, page.Page);
        Assert.Equal(20, page.PageSize);
    }
}
