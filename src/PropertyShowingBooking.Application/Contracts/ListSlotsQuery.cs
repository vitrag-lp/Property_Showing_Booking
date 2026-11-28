namespace PropertyShowingBooking.Application.Contracts;

public sealed class ListSlotsQuery
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public string? PropertyId { get; set; }

    public DateTimeOffset? From { get; set; }

    public DateTimeOffset? To { get; set; }

    public int? Page { get; set; }

    public int? PageSize { get; set; }
}

