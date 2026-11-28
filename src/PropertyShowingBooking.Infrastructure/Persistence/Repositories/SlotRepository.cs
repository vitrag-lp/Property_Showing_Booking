using Microsoft.EntityFrameworkCore;
using PropertyShowingBooking.Application.Abstractions;
using PropertyShowingBooking.Application.Contracts;
using PropertyShowingBooking.Domain.ShowingSlots;

namespace PropertyShowingBooking.Infrastructure.Persistence.Repositories;

public sealed class SlotRepository : ISlotRepository
{
    private readonly AppDbContext _db;

    public SlotRepository(AppDbContext db)
    {
        _db = db;
    }

    public Task AddAsync(ShowingSlot slot, CancellationToken cancellationToken = default) =>
        _db.ShowingSlots.AddAsync(slot, cancellationToken).AsTask();

    public Task<ShowingSlot?> GetByIdNoTrackingAsync(Guid id, CancellationToken cancellationToken = default) =>
        _db.ShowingSlots
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

    public async Task<PagedResult<SlotResponse>> ListAsync(
        ListSlotsQuery query,
        CancellationToken cancellationToken = default)
    {
        var page = Math.Max(1, query.Page ?? 1);
        var pageSize = Math.Clamp(query.PageSize ?? ListSlotsQuery.DefaultPageSize, 1, ListSlotsQuery.MaxPageSize);

        var queryable = _db.ShowingSlots.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.PropertyId))
        {
            var propertyId = query.PropertyId.Trim();
            queryable = queryable.Where(s => s.PropertyId == propertyId);
        }

        if (query.From.HasValue)
        {
            var from = query.From.Value.ToUniversalTime();
            queryable = queryable.Where(s => s.StartsAt >= from);
        }

        if (query.To.HasValue)
        {
            var to = query.To.Value.ToUniversalTime();
            queryable = queryable.Where(s => s.StartsAt <= to);
        }

        var totalCount = await queryable.CountAsync(cancellationToken);

        var items = await queryable
            .OrderBy(s => s.StartsAt)
            .ThenBy(s => s.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(s => new SlotResponse(
                s.Id,
                s.PropertyId,
                s.StartsAt,
                s.DurationMinutes,
                s.Capacity,
                s.BookedSeats,
                s.Capacity - s.BookedSeats,
                s.CreatedAt,
                s.UpdatedAt))
            .ToListAsync(cancellationToken);

        return new PagedResult<SlotResponse>(items, page, pageSize, totalCount);
    }

    public Task<int> TryReserveSeatsAsync(
        Guid slotId,
        int partySize,
        CancellationToken cancellationToken = default) =>
        _db.Database.ExecuteSqlInterpolatedAsync(
            $"""
             UPDATE showing_slots
             SET booked_seats = booked_seats + {partySize},
                 updated_at = now()
             WHERE id = {slotId}
               AND booked_seats + {partySize} <= capacity
               AND starts_at > now()
             """,
            cancellationToken);

    public Task<int> ReleaseSeatsAsync(
        Guid slotId,
        int partySize,
        CancellationToken cancellationToken = default) =>
        _db.Database.ExecuteSqlInterpolatedAsync(
            $"""
             UPDATE showing_slots
             SET booked_seats = GREATEST(booked_seats - {partySize}, 0),
                 updated_at = now()
             WHERE id = {slotId}
             """,
            cancellationToken);
}
