using PropertyShowingBooking.Domain.Common;

namespace PropertyShowingBooking.Domain.Bookings;

public sealed class Booking
{
    private Booking()
    {
    }

    public Guid Id { get; private set; }

    public Guid SlotId { get; private set; }

    /// <summary>Original trimmed email, kept for display.</summary>
    public string RenterEmail { get; private set; } = string.Empty;

    /// <summary>Lower-cased email used by the partial unique index and duplicate checks.</summary>
    public string NormalizedRenterEmail { get; private set; } = string.Empty;

    public int PartySize { get; private set; }

    public BookingStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Booking Create(
        Guid slotId,
        string renterEmail,
        int partySize,
        DateTimeOffset now)
    {
        if (slotId == Guid.Empty)
        {
            throw new DomainValidationException("slot_id_required", "SlotId is required.");
        }

        if (!EmailNormalizer.TryNormalize(renterEmail, out var normalizedEmail))
        {
            throw new DomainValidationException("invalid_email", "RenterEmail must be a valid email address.");
        }

        if (partySize is < 1 or > 6)
        {
            throw new DomainValidationException("invalid_party_size", "PartySize must be between 1 and 6.");
        }

        var utcNow = now.ToUniversalTime();

        return new Booking
        {
            Id = Guid.NewGuid(),
            SlotId = slotId,
            RenterEmail = renterEmail.Trim(),
            NormalizedRenterEmail = normalizedEmail,
            PartySize = partySize,
            Status = BookingStatus.Confirmed,
            CreatedAt = utcNow,
            UpdatedAt = utcNow
        };
    }
}
