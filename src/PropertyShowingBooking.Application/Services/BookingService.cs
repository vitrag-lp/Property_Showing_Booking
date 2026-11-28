using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PropertyShowingBooking.Application.Abstractions;
using PropertyShowingBooking.Application.Common;
using PropertyShowingBooking.Application.Contracts;
using PropertyShowingBooking.Domain.Bookings;
using PropertyShowingBooking.Domain.Common;
using PropertyShowingBooking.Domain.Idempotency;

namespace PropertyShowingBooking.Application.Services;

public sealed class BookingService : IBookingService
{
    private const string DuplicateBookingCode = "duplicate_active_booking";

    private readonly ISlotRepository _slots;
    private readonly IBookingRepository _bookings;
    private readonly IBookingHistoryRepository _history;
    private readonly IIdempotencyStore _idempotency;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISlotReadCache _cache;
    private readonly ICurrentUser _currentUser;
    private readonly SecurityOptions _securityOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<BookingService> _logger;

    public BookingService(
        ISlotRepository slots,
        IBookingRepository bookings,
        IBookingHistoryRepository history,
        IIdempotencyStore idempotency,
        IUnitOfWork unitOfWork,
        ISlotReadCache cache,
        ICurrentUser currentUser,
        IOptions<SecurityOptions> securityOptions,
        TimeProvider timeProvider,
        ILogger<BookingService> logger)
    {
        _slots = slots;
        _bookings = bookings;
        _history = history;
        _idempotency = idempotency;
        _unitOfWork = unitOfWork;
        _cache = cache;
        _currentUser = currentUser;
        _securityOptions = securityOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<BookingCreationResult> CreateAsync(
        Guid slotId,
        CreateBookingRequest request,
        string? idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow();

        if (!EmailNormalizer.TryNormalize(request.RenterEmail, out var normalizedEmail))
        {
            throw new DomainValidationException("invalid_email", "RenterEmail must be a valid email address.");
        }

        idempotencyKey = NormalizeIdempotencyKey(idempotencyKey);
        var requestHash = ComputeRequestHash(slotId, normalizedEmail, request.PartySize);

        await using var transaction = await _unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken);

        try
        {
            if (idempotencyKey is not null)
            {
                var ownsKey = await _idempotency.TryBeginAsync(idempotencyKey, requestHash, now, cancellationToken);
                if (!ownsKey)
                {
                    var replay = await ReplayAsync(idempotencyKey, requestHash, cancellationToken);
                    await transaction.RollbackAsync(CancellationToken.None);
                    return replay;
                }
            }

            var slot = await _slots.GetByIdNoTrackingAsync(slotId, cancellationToken)
                       ?? throw new NotFoundException("slot_not_found", "The showing slot was not found.");

            if (slot.HasStarted(now))
            {
                throw new ConflictException("slot_started", "The showing slot has already started.");
            }

            if (slot.SeatsRemaining < request.PartySize)
            {
                throw new ConflictException(
                    "slot_capacity_exceeded",
                    "There are not enough seats remaining for this party.");
            }

            if (await _bookings.ExistsActiveAsync(slotId, normalizedEmail, cancellationToken))
            {
                throw new ConflictException(
                    DuplicateBookingCode,
                    "The renter already has an active booking for this slot.");
            }

            var booking = Booking.Create(slotId, request.RenterEmail, request.PartySize, now);

            // Insert first so the partial unique index can reject a concurrent
            // duplicate before any seats are consumed. The whole unit is rolled
            // back if either this insert or the reservation fails.
            await _bookings.AddAsync(booking, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            // Atomic, guarded seat reservation. The capacity check and increment
            // are one statement, so concurrent writers cannot oversell.
            var reserved = await _slots.TryReserveSeatsAsync(slotId, booking.PartySize, cancellationToken);
            if (reserved != 1)
            {
                throw new ConflictException(
                    "slot_unavailable",
                    "The showing slot is full or is no longer bookable.");
            }

            var historyEntry = BookingHistory.CreateInitial(booking.Id, BookingActor.Renter, now);
            await _history.AddAsync(historyEntry, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            var response = BookingResponse.From(booking);

            if (idempotencyKey is not null)
            {
                var body = JsonSerializer.Serialize(response, JsonDefaults.Options);
                await _idempotency.CompleteAsync(idempotencyKey, 201, body, now, cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            await _cache.InvalidateAsync(CancellationToken.None);

            _logger.LogInformation(
                "Booking {BookingId} created for slot {SlotId} with party size {PartySize}",
                booking.Id,
                slotId,
                booking.PartySize);

            return new BookingCreationResult(response, Replayed: false);
        }
        catch
        {
            await SafeRollbackAsync(transaction);
            throw;
        }
    }

    public async Task<BookingResponse> TransitionAsync(
        Guid bookingId,
        TransitionBookingRequest request,
        CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow();

        if (!Enum.TryParse<BookingStatus>(request.To?.Trim(), ignoreCase: true, out var targetStatus)
            || targetStatus is not (BookingStatus.Cancelled or BookingStatus.Attended or BookingStatus.NoShow))
        {
            throw new DomainValidationException(
                "invalid_target_status",
                "'to' must be one of: Cancelled, Attended, NoShow.");
        }

        if (!BookingActorExtensions.TryParse(request.Actor, out var requestedActor))
        {
            throw new DomainValidationException("invalid_actor", "'actor' must be one of: owner, renter.");
        }

        var actor = ResolveActor(requestedActor);

        var booking = await _bookings.GetByIdNoTrackingAsync(bookingId, cancellationToken)
                      ?? throw new NotFoundException("booking_not_found", "The booking was not found.");

        var slot = await _slots.GetByIdNoTrackingAsync(booking.SlotId, cancellationToken)
                   ?? throw new NotFoundException("slot_not_found", "The showing slot was not found.");

        var decision = BookingStateMachine.Evaluate(
            booking.Status,
            targetStatus,
            actor,
            slot.StartsAt,
            now,
            request.Reason);

        if (!decision.IsAllowed)
        {
            throw new ConflictException(decision.ErrorCode!, decision.ErrorMessage!);
        }

        await using var transaction = await _unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken);

        try
        {
            var transitioned = await _bookings.TryTransitionAsync(bookingId, targetStatus, cancellationToken);
            if (transitioned != 1)
            {
                throw new ConflictException(
                    "invalid_transition",
                    "The booking state changed or the transition is no longer allowed.");
            }

            if (targetStatus == BookingStatus.Cancelled)
            {
                var released = await _slots.ReleaseSeatsAsync(booking.SlotId, booking.PartySize, cancellationToken);
                if (released != 1)
                {
                    throw new ConflictException("slot_not_found", "The showing slot was not found.");
                }
            }

            var historyEntry = BookingHistory.CreateTransition(
                booking.Id,
                BookingStatus.Confirmed,
                targetStatus,
                actor,
                request.Reason,
                now);

            await _history.AddAsync(historyEntry, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            await _cache.InvalidateAsync(CancellationToken.None);

            _logger.LogInformation(
                "Booking {BookingId} transitioned from {PreviousStatus} to {NewStatus} by {Actor}",
                booking.Id,
                booking.Status,
                targetStatus,
                actor.ToWireValue());

            return BookingResponse.From(booking, targetStatus, now);
        }
        catch
        {
            await SafeRollbackAsync(transaction);
            throw;
        }
    }

    public async Task<IReadOnlyList<BookingHistoryResponse>> GetHistoryAsync(
        Guid bookingId,
        CancellationToken cancellationToken = default)
    {
        var booking = await _bookings.GetByIdNoTrackingAsync(bookingId, cancellationToken)
                      ?? throw new NotFoundException("booking_not_found", "The booking was not found.");

        var entries = await _history.ListByBookingIdAsync(booking.Id, cancellationToken);
        return entries.Select(BookingHistoryResponse.From).ToArray();
    }

    private BookingActor ResolveActor(BookingActor requestedActor)
    {
        if (_currentUser.IsAuthenticated)
        {
            // In production the client-supplied actor is ignored. Identity and
            // role come exclusively from validated JWT claims.
            if (_currentUser.Roles.Contains("owner", StringComparer.OrdinalIgnoreCase))
            {
                return BookingActor.Owner;
            }

            if (_currentUser.Roles.Contains("renter", StringComparer.OrdinalIgnoreCase))
            {
                return BookingActor.Renter;
            }

            throw new ForbiddenException("actor_role_missing", "The authenticated principal has no owner or renter role.");
        }

        if (!_securityOptions.AllowClientActorFallback)
        {
            throw new ForbiddenException(
                "authentication_required",
                "Authentication is required; the actor cannot be supplied by the client.");
        }

        return requestedActor;
    }

    private async Task<BookingCreationResult> ReplayAsync(
        string idempotencyKey,
        string requestHash,
        CancellationToken cancellationToken)
    {
        var record = await _idempotency.GetAsync(idempotencyKey, cancellationToken)
                     ?? throw new ConflictException(
                         "idempotency_in_progress",
                         "A request with this Idempotency-Key is still in progress. Retry shortly.");

        if (!string.Equals(record.RequestHash, requestHash, StringComparison.Ordinal))
        {
            throw new ConflictException(
                "idempotency_key_reuse",
                "The Idempotency-Key has already been used with a different request payload.");
        }

        if (record.ResponseStatusCode is null || record.ResponseBody is null)
        {
            throw new ConflictException(
                "idempotency_in_progress",
                "A request with this Idempotency-Key is still in progress. Retry shortly.");
        }

        var response = JsonSerializer.Deserialize<BookingResponse>(record.ResponseBody, JsonDefaults.Options)
                       ?? throw new ConflictException("idempotency_corrupt", "The stored idempotent response could not be read.");

        _logger.LogInformation("Replayed idempotent booking response for key {IdempotencyKey}", idempotencyKey);
        return new BookingCreationResult(response, Replayed: true);
    }

    private static string? NormalizeIdempotencyKey(string? idempotencyKey)
    {
        if (idempotencyKey is null)
        {
            return null;
        }

        var trimmed = idempotencyKey.Trim();
        if (trimmed.Length == 0)
        {
            throw new DomainValidationException("invalid_idempotency_key", "Idempotency-Key must not be empty.");
        }

        if (trimmed.Length > IdempotencyRecord.MaxKeyLength)
        {
            throw new DomainValidationException(
                "invalid_idempotency_key",
                $"Idempotency-Key must be at most {IdempotencyRecord.MaxKeyLength} characters.");
        }

        return trimmed;
    }

    private static string ComputeRequestHash(Guid slotId, string normalizedEmail, int partySize)
    {
        var payload = $"{slotId:N}|{normalizedEmail}|{partySize}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static async Task SafeRollbackAsync(IUnitOfWorkTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch
        {
            // The connection may already be gone; nothing useful to do here.
        }
    }
}
