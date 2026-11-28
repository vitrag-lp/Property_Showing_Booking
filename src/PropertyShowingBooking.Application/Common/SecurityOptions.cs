namespace PropertyShowingBooking.Application.Common;

public sealed class SecurityOptions
{
    public const string SectionName = "Security";

    /// <summary>
    /// Development-only escape hatch: when true and the request is anonymous,
    /// the actor from the request body is trusted. Must be false in production,
    /// where actor identity is derived exclusively from authenticated claims.
    /// </summary>
    public bool AllowClientActorFallback { get; set; } = true;
}
