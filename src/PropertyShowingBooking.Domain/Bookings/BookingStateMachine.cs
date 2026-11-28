namespace PropertyShowingBooking.Domain.Bookings;

public readonly record struct TransitionDecision(bool IsAllowed, string? ErrorCode, string? ErrorMessage)
{
    public static TransitionDecision Allow() => new(true, null, null);

    public static TransitionDecision Reject(string code, string message) => new(false, code, message);
}

/// <summary>
/// The booking state machine. Pure domain logic, independent of HTTP and storage.
/// </summary>
public static class BookingStateMachine
{
    public const int MaxReasonLength = 500;

    public static TransitionDecision Evaluate(
        BookingStatus currentStatus,
        BookingStatus targetStatus,
        BookingActor actor,
        DateTimeOffset slotStartsAt,
        DateTimeOffset now,
        string? reason)
    {
        if (targetStatus == BookingStatus.Confirmed)
        {
            return TransitionDecision.Reject("invalid_target_status", "Confirmed is not a valid transition target.");
        }

        if (!Enum.IsDefined(targetStatus))
        {
            return TransitionDecision.Reject("invalid_target_status", "The target status is not supported.");
        }

        if (currentStatus.IsFinal())
        {
            return TransitionDecision.Reject(
                "booking_final_state",
                $"Booking is in the final state '{currentStatus}' and can no longer transition.");
        }

        if (currentStatus != BookingStatus.Confirmed)
        {
            return TransitionDecision.Reject(
                "invalid_transition",
                $"Transition from '{currentStatus}' to '{targetStatus}' is not allowed.");
        }

        var utcNow = now.ToUniversalTime();
        var utcStartsAt = slotStartsAt.ToUniversalTime();

        return targetStatus switch
        {
            BookingStatus.Cancelled => EvaluateCancellation(actor, utcStartsAt, utcNow, reason),
            BookingStatus.Attended or BookingStatus.NoShow =>
                EvaluatePostShowingTransition(actor, utcStartsAt, utcNow),
            _ => TransitionDecision.Reject("invalid_target_status", "The target status is not supported.")
        };
    }

    private static TransitionDecision EvaluateCancellation(
        BookingActor actor,
        DateTimeOffset startsAt,
        DateTimeOffset now,
        string? reason)
    {
        if (actor is not (BookingActor.Owner or BookingActor.Renter))
        {
            return TransitionDecision.Reject("actor_not_allowed", "Only the owner or the renter can cancel a booking.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return TransitionDecision.Reject("reason_required", "Cancellation requires a reason.");
        }

        if (reason.Length > MaxReasonLength)
        {
            return TransitionDecision.Reject("reason_too_long", $"Reason must be at most {MaxReasonLength} characters.");
        }

        if (now >= startsAt)
        {
            return TransitionDecision.Reject(
                "cancellation_window_closed",
                "Cancellation is only allowed before the showing slot starts.");
        }

        return TransitionDecision.Allow();
    }

    private static TransitionDecision EvaluatePostShowingTransition(
        BookingActor actor,
        DateTimeOffset startsAt,
        DateTimeOffset now)
    {
        if (actor != BookingActor.Owner)
        {
            return TransitionDecision.Reject("actor_not_allowed", "Only the owner can mark a booking as attended or no-show.");
        }

        if (now < startsAt)
        {
            return TransitionDecision.Reject(
                "slot_not_started",
                "Attended and NoShow transitions are only allowed after the showing slot starts.");
        }

        return TransitionDecision.Allow();
    }
}
