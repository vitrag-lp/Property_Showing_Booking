namespace PropertyShowingBooking.Domain.Common;

/// <summary>
/// Base type for expected business failures. These are translated to HTTP problem
/// responses by the API layer; they are not programming errors.
/// </summary>
public abstract class DomainException : Exception
{
    protected DomainException(string code, string message) : base(message)
    {
        Code = code;
    }

    public string Code { get; }
}

/// <summary>Invalid input or a broken business invariant (HTTP 400).</summary>
public sealed class DomainValidationException : DomainException
{
    public DomainValidationException(string code, string message) : base(code, message)
    {
    }
}

/// <summary>A request that conflicts with current state (HTTP 409).</summary>
public sealed class ConflictException : DomainException
{
    public ConflictException(string code, string message) : base(code, message)
    {
    }
}

/// <summary>A resource referenced by the request does not exist (HTTP 404).</summary>
public sealed class NotFoundException : DomainException
{
    public NotFoundException(string code, string message) : base(code, message)
    {
    }
}

/// <summary>The caller is not allowed to perform the operation (HTTP 403).</summary>
public sealed class ForbiddenException : DomainException
{
    public ForbiddenException(string code, string message) : base(code, message)
    {
    }
}
