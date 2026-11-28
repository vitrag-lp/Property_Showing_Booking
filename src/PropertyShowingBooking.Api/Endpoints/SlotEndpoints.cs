using Microsoft.AspNetCore.Http.HttpResults;
using PropertyShowingBooking.Api.Filters;
using PropertyShowingBooking.Application.Contracts;
using PropertyShowingBooking.Application.Services;

namespace PropertyShowingBooking.Api.Endpoints;

public static class SlotEndpoints
{
    public static RouteGroupBuilder MapSlotEndpoints(
        this RouteGroupBuilder group,
        ApiEndpointOptions options)
    {
        var slots = group.MapGroup("/slots").WithTags("Slots");

        var create = slots
            .MapPost("/", CreateSlotAsync)
            .WithName("CreateSlot")
            .WithSummary("Create a showing slot")
            .WithDescription("Creates a bookable showing slot for a property. StartsAt must be in the future.")
            .Produces<SlotResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .AddEndpointFilter<ValidationFilter<CreateSlotRequest>>();

        if (options.AuthEnabled)
        {
            create.RequireAuthorization("Owner");
        }

        var list = slots
            .MapGet("/", ListSlotsAsync)
            .WithName("ListSlots")
            .WithSummary("List showing slots")
            .WithDescription("Lists showing slots filtered by property and start-time range, ordered by StartsAt ascending.")
            .Produces<PagedResult<SlotResponse>>()
            .ProducesValidationProblem()
            .AddEndpointFilter<ValidationFilter<ListSlotsQuery>>();

        if (options.RateLimitingEnabled)
        {
            list.RequireRateLimiting("reads");
        }

        return group;
    }

    private static async Task<IResult> CreateSlotAsync(
        CreateSlotRequest request,
        ISlotService slotService,
        CancellationToken cancellationToken)
    {
        var response = await slotService.CreateAsync(request, cancellationToken);
        return Results.Created($"/api/v1/slots/{response.Id}", response);
    }

    private static async Task<IResult> ListSlotsAsync(
        [AsParameters] ListSlotsQuery query,
        ISlotService slotService,
        CancellationToken cancellationToken)
    {
        var response = await slotService.ListAsync(query, cancellationToken);
        return Results.Ok(response);
    }
}
