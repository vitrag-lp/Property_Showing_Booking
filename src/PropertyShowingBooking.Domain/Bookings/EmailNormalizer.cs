using System.Net.Mail;

namespace PropertyShowingBooking.Domain.Bookings;

public static class EmailNormalizer
{
    public const int MaxEmailLength = 320;

    /// <summary>
    /// Validates an email address and returns its normalized (trimmed, lower-case)
    /// form used for duplicate detection. The original trimmed value is kept for
    /// display purposes on the booking.
    /// </summary>
    public static bool TryNormalize(string? email, out string normalized)
    {
        normalized = string.Empty;

        if (string.IsNullOrWhiteSpace(email))
        {
            return false;
        }

        var trimmed = email.Trim();
        if (trimmed.Length > MaxEmailLength)
        {
            return false;
        }

        if (!MailAddress.TryCreate(trimmed, out var address))
        {
            return false;
        }

        // Reject display-name forms such as "Jane <jane@example.com>".
        if (!string.Equals(address.Address, trimmed, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        normalized = trimmed.ToLowerInvariant();
        return true;
    }
}
