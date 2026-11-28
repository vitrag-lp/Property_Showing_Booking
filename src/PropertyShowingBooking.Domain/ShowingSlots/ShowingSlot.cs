using PropertyShowingBooking.Domain.Common;

namespace PropertyShowingBooking.Domain.ShowingSlots;

public sealed class ShowingSlot
{
    private ShowingSlot()
    {
    }

    public Guid Id { get; private set; }

    public string PropertyId { get; private set; } = string.Empty;

    /// <summary>Always stored as UTC (PostgreSQL timestamptz).</summary>
    public DateTimeOffset StartsAt { get; private set; }

    public int DurationMinutes { get; private set; }

    public int Capacity { get; private set; }

    public int BookedSeats { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public int SeatsRemaining => Capacity - BookedSeats;

    public static ShowingSlot Create(
        string propertyId,
        DateTimeOffset startsAt,
        int durationMinutes,
        int capacity,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(propertyId))
        {
            throw new DomainValidationException("property_id_required", "PropertyId is required.");
        }

        var normalizedPropertyId = propertyId.Trim();
        if (normalizedPropertyId.Length > ShowingSlotRules.MaxPropertyIdLength)
        {
            throw new DomainValidationException(
                "property_id_too_long",
                $"PropertyId must be at most {ShowingSlotRules.MaxPropertyIdLength} characters.");
        }

        if (startsAt == default)
        {
            throw new DomainValidationException("starts_at_required", "StartsAt is required.");
        }

        var utcStartsAt = startsAt.ToUniversalTime();
        var utcNow = now.ToUniversalTime();

        if (utcStartsAt <= utcNow)
        {
            throw new DomainValidationException("starts_at_in_past", "StartsAt must be in the future.");
        }

        if (durationMinutes is < ShowingSlotRules.MinDurationMinutes or > ShowingSlotRules.MaxDurationMinutes)
        {
            throw new DomainValidationException(
                "invalid_duration",
                $"DurationMinutes must be between {ShowingSlotRules.MinDurationMinutes} and {ShowingSlotRules.MaxDurationMinutes}.");
        }

        if (capacity is < ShowingSlotRules.MinCapacity or > ShowingSlotRules.MaxCapacity)
        {
            throw new DomainValidationException(
                "invalid_capacity",
                $"Capacity must be between {ShowingSlotRules.MinCapacity} and {ShowingSlotRules.MaxCapacity}.");
        }

        return new ShowingSlot
        {
            Id = Guid.NewGuid(),
            PropertyId = normalizedPropertyId,
            StartsAt = utcStartsAt,
            DurationMinutes = durationMinutes,
            Capacity = capacity,
            BookedSeats = 0,
            CreatedAt = utcNow,
            UpdatedAt = utcNow
        };
    }

    public bool HasStarted(DateTimeOffset now) => StartsAt <= now.ToUniversalTime();

    public bool IsBookable(DateTimeOffset now) => !HasStarted(now);

    public bool CanAccept(int partySize, DateTimeOffset now) =>
        partySize > 0 && IsBookable(now) && BookedSeats + partySize <= Capacity;

    /// <summary>
    /// In-memory reservation used by domain tests and non-concurrent paths. The
    /// production booking path deliberately uses a guarded SQL UPDATE instead, so
    /// that the capacity check and the increment are a single atomic operation.
    /// </summary>
    public void ReserveSeats(int partySize, DateTimeOffset now)
    {
        if (partySize < 1)
        {
            throw new DomainValidationException("invalid_party_size", "PartySize must be at least 1.");
        }

        if (HasStarted(now))
        {
            throw new ConflictException("slot_started", "The showing slot has already started.");
        }

        if (BookedSeats + partySize > Capacity)
        {
            throw new ConflictException("slot_capacity_exceeded", "There are not enough seats remaining for this party.");
        }

        BookedSeats += partySize;
        UpdatedAt = now.ToUniversalTime();
    }

    /// <summary>In-memory release counterpart; production uses a guarded SQL decrement.</summary>
    public void ReleaseSeats(int partySize, DateTimeOffset now)
    {
        if (partySize < 1)
        {
            throw new DomainValidationException("invalid_party_size", "PartySize must be at least 1.");
        }

        BookedSeats = Math.Max(0, BookedSeats - partySize);
        UpdatedAt = now.ToUniversalTime();
    }
}
