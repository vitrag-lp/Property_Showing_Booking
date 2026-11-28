namespace PropertyShowingBooking.Infrastructure.Caching;

public sealed class CacheOptions
{
    public const string SectionName = "Cache";

    public int ListTtlSeconds { get; set; } = 15;

    public int LocalTtlSeconds { get; set; } = 5;
}
