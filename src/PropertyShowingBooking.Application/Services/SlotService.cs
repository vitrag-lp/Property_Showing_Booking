using Microsoft.Extensions.Logging;
using PropertyShowingBooking.Application.Abstractions;
using PropertyShowingBooking.Application.Contracts;
using PropertyShowingBooking.Domain.ShowingSlots;

namespace PropertyShowingBooking.Application.Services;

public sealed class SlotService : ISlotService
{
    private readonly ISlotRepository _slots;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISlotReadCache _cache;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SlotService> _logger;

    public SlotService(
        ISlotRepository slots,
        IUnitOfWork unitOfWork,
        ISlotReadCache cache,
        TimeProvider timeProvider,
        ILogger<SlotService> logger)
    {
        _slots = slots;
        _unitOfWork = unitOfWork;
        _cache = cache;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<SlotResponse> CreateAsync(CreateSlotRequest request, CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow();
        var slot = ShowingSlot.Create(
            request.PropertyId,
            request.StartsAt,
            request.DurationMinutes,
            request.Capacity,
            now);

        await _slots.AddAsync(slot, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _cache.InvalidateAsync(CancellationToken.None);

        _logger.LogInformation(
            "Showing slot {SlotId} created for property {PropertyId} starting {StartsAt:O}",
            slot.Id,
            slot.PropertyId,
            slot.StartsAt);

        return SlotResponse.From(slot);
    }

    public Task<PagedResult<SlotResponse>> ListAsync(ListSlotsQuery query, CancellationToken cancellationToken = default)
    {
        var normalized = Normalize(query);

        return _cache.GetOrCreateListAsync(
            normalized,
            ct => _slots.ListAsync(normalized, ct),
            cancellationToken);
    }

    private static ListSlotsQuery Normalize(ListSlotsQuery query) => new()
    {
        PropertyId = string.IsNullOrWhiteSpace(query.PropertyId) ? null : query.PropertyId.Trim(),
        From = query.From?.ToUniversalTime(),
        To = query.To?.ToUniversalTime(),
        Page = query.Page ?? 1,
        PageSize = query.PageSize ?? ListSlotsQuery.DefaultPageSize
    };
}
