using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PropertyShowingBooking.Api.Filters;
using PropertyShowingBooking.Application.Contracts;
using PropertyShowingBooking.Application.Services;

namespace PropertyShowingBooking.Api.Endpoints;

public static class BookingEndpoints
{
    public static RouteGroupBuilder MapBookingEndpoints(
        this RouteGroupBuilder group,
        ApiEndpointOptions options)
    {
        var create = group
            .MapPost("/slots/{slotId:guid}/bookings", CreateBookingAsync)
            .WithName("CreateBooking")
            .WithTags("Bookings")
            .WithSummary("Book seats on a showing slot")
            .WithDescription(
                "Atomically reserves seats for a party. Supports an optional Idempotency-Key header. " +
                "Returns 409 when seats are unavailable, the slot started, or the renter already has an active booking.")
            .Produces<BookingResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .AddEndpointFilter<ValidationFilter<CreateBookingRequest>>()
            .WithRequestTimeout("booking");

        var transition = group
            .MapPost("/bookings/{bookingId:guid}/transitions", TransitionAsync)
            .WithName("TransitionBooking")
            .WithTags("Bookings")
            .WithSummary("Transition a booking state")
            .WithDescription(
                "Confirmed bookings may be cancelled before the slot starts (owner or renter) " +
                "or marked Attended/NoShow after it starts (owner only). Final states cannot transition.")
            .Produces<BookingResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .AddEndpointFilter<ValidationFilter<TransitionBookingRequest>>()
            .WithRequestTimeout("booking");

        var history = group
            .MapGet("/bookings/{bookingId:guid}/history", GetHistoryAsync)
            .WithName("GetBookingHistory")
            .WithTags("Bookings")
            .WithSummary("Get booking state history")
            .WithDescription("Returns the immutable audit trail for a booking, ordered by timestamp ascending.")
            .Produces<IReadOnlyList<BookingHistoryResponse>>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        if (options.AuthEnabled)
        {
            create.RequireAuthorization("RenterOrOwner");
            transition.RequireAuthorization("RenterOrOwner");
            history.RequireAuthorization("RenterOrOwner");
        }

        if (options.RateLimitingEnabled)
        {
            create.RequireRateLimiting("bookings");
            transition.RequireRateLimiting("bookings");
        }

        return group;
    }

    private static async Task<IResult> CreateBookingAsync(
        Guid slotId,
        CreateBookingRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IBookingService bookingService,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var result = await bookingService.CreateAsync(slotId, request, idempotencyKey, cancellationToken);

        httpContext.Response.Headers["Idempotency-Replayed"] = result.Replayed ? "true" : "false";

        return Results.Created($"/api/v1/bookings/{result.Booking.Id}", result.Booking);
    }

    private static async Task<IResult> TransitionAsync(
        Guid bookingId,
        TransitionBookingRequest request,
        IBookingService bookingService,
        CancellationToken cancellationToken)
    {
        var response = await bookingService.TransitionAsync(bookingId, request, cancellationToken);
        return Results.Ok(response);
    }

    private static async Task<IResult> GetHistoryAsync(
        Guid bookingId,
        IBookingService bookingService,
        CancellationToken cancellationToken)
    {
        var response = await bookingService.GetHistoryAsync(bookingId, cancellationToken);
        return Results.Ok(response);
    }
}

