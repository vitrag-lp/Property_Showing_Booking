using PropertyShowingBooking.Application.Contracts;

namespace PropertyShowingBooking.Application.Services;

public interface ISlotService
{
    Task<SlotResponse> CreateAsync(CreateSlotRequest request, CancellationToken cancellationToken = default);

    Task<PagedResult<SlotResponse>> ListAsync(ListSlotsQuery query, CancellationToken cancellationToken = default);
}

public interface IBookingService
{
    Task<BookingCreationResult> CreateAsync(
        Guid slotId,
        CreateBookingRequest request,
        string? idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<BookingResponse> TransitionAsync(
        Guid bookingId,
        TransitionBookingRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BookingHistoryResponse>> GetHistoryAsync(
        Guid bookingId,
        CancellationToken cancellationToken = default);
}
