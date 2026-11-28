using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using PropertyShowingBooking.Domain.Common;

namespace PropertyShowingBooking.Api.Middleware;

public sealed class GlobalExceptionHandler : IExceptionHandler
{
    private readonly ILogger<GlobalExceptionHandler> _logger;

    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger)
    {
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            _logger.LogDebug(
                "Request {Method} {Path} was cancelled by the client.",
                httpContext.Request.Method,
                httpContext.Request.Path);
            return true;
        }

        var (statusCode, title, detail, code) = Map(exception);

        if (statusCode >= StatusCodes.Status500InternalServerError)
        {
            _logger.LogError(
                exception,
                "Unhandled exception for {Method} {Path} (trace {TraceId})",
                httpContext.Request.Method,
                httpContext.Request.Path,
                Activity.Current?.Id ?? httpContext.TraceIdentifier);
        }
        else
        {
            _logger.LogWarning(
                "Request {Method} {Path} failed with {StatusCode} ({Code}): {Detail}",
                httpContext.Request.Method,
                httpContext.Request.Path,
                statusCode,
                code,
                detail);
        }

        if (httpContext.Response.HasStarted)
        {
            return false;
        }

        httpContext.Response.StatusCode = statusCode;

        if (statusCode == StatusCodes.Status503ServiceUnavailable)
        {
            httpContext.Response.Headers["Retry-After"] = "1";
        }

        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Type = $"https://httpstatuses.com/{statusCode}",
            Instance = httpContext.Request.Path
        };

        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = Activity.Current?.Id ?? httpContext.TraceIdentifier;

        if (exception is FluentValidation.ValidationException validationException)
        {
            problem.Extensions["errors"] = validationException.Errors
                .GroupBy(error => error.PropertyName)
                .ToDictionary(
                    group => group.Key,
                    group => group.Select(error => error.ErrorMessage).ToArray());
        }

        await httpContext.Response.WriteAsJsonAsync(problem, cancellationToken);
        return true;
    }

    private static (int StatusCode, string Title, string Detail, string Code) Map(Exception exception) =>
        exception switch
        {
            DomainValidationException domainValidation =>
                (StatusCodes.Status400BadRequest, "Invalid request", domainValidation.Message, domainValidation.Code),

            ConflictException conflict =>
                (StatusCodes.Status409Conflict, "Conflict", conflict.Message, conflict.Code),

            NotFoundException notFound =>
                (StatusCodes.Status404NotFound, "Not found", notFound.Message, notFound.Code),

            ForbiddenException forbidden =>
                (StatusCodes.Status403Forbidden, "Forbidden", forbidden.Message, forbidden.Code),

            FluentValidation.ValidationException =>
                (StatusCodes.Status400BadRequest, "Validation failed", "One or more validation errors occurred.", "validation_error"),

            BadHttpRequestException badRequest =>
                (badRequest.StatusCode, "Bad request", "The request could not be processed.", "bad_request"),

            OperationCanceledException =>
                (StatusCodes.Status504GatewayTimeout, "Request timed out", "The request did not complete in time.", "timeout"),

            _ when IsDatabaseUnavailable(exception) =>
                (StatusCodes.Status503ServiceUnavailable, "Service unavailable",
                    "The database is temporarily unavailable or at connection capacity. Retry shortly.",
                    "database_unavailable"),

            _ => (StatusCodes.Status500InternalServerError, "Unexpected error",
                "An unexpected error occurred while processing the request.", "internal_error")
        };

    private static bool IsDatabaseUnavailable(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is Npgsql.PostgresException postgresException
                && (postgresException.IsTransient
                    || postgresException.SqlState is "53300" or "57P01" or "57P02" or "57P03"
                        or "08001" or "08004" or "08006"))
            {
                return true;
            }

            if (current is Npgsql.NpgsqlException { IsTransient: true })
            {
                return true;
            }
        }

        return false;
    }
}
