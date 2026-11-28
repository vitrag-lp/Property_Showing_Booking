namespace PropertyShowingBooking.Domain.Idempotency;

/// <summary>
/// Persisted idempotency record for booking creation. The key is unique across
/// all API instances; concurrent duplicates block on the unique index and then
/// replay the stored response.
/// </summary>
public sealed class IdempotencyRecord
{
    public const int MaxKeyLength = 128;

    private IdempotencyRecord()
    {
    }

    public string Key { get; private set; } = string.Empty;

    public string RequestHash { get; private set; } = string.Empty;

    public int? ResponseStatusCode { get; private set; }

    public string? ResponseBody { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }
}
