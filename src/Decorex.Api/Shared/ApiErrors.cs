using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Decorex.Api.Shared;

public class DomainException : Exception
{
    public string ErrorCode { get; }
    public int StatusCode { get; }
    public IDictionary<string, object?>? Extensions { get; }

    public DomainException(
        string errorCode,
        string message,
        int statusCode = StatusCodes.Status400BadRequest,
        IDictionary<string, object?>? extensions = null) : base(message)
    {
        ErrorCode = errorCode;
        StatusCode = statusCode;
        Extensions = extensions;
    }
}

public class PrerequisiteMissingException : DomainException
{
    public PrerequisiteMissingException(
        string message,
        IReadOnlyList<string> missingKeys,
        string remediationRoute)
        : base(
            "PREREQUISITE_MISSING",
            message,
            StatusCodes.Status409Conflict,
            new Dictionary<string, object?>
            {
                ["missingKeys"] = missingKeys,
                ["remediationRoute"] = remediationRoute
            })
    {
    }
}

public class ExternalProviderException : DomainException
{
    public ExternalProviderException(string providerName, string message)
        : base(
            "EXTERNAL_PROVIDER_UNAVAILABLE",
            message,
            StatusCodes.Status503ServiceUnavailable,
            new Dictionary<string, object?>
            {
                ["provider"] = providerName,
                ["retryable"] = true
            })
    {
    }
}

public class GlobalExceptionHandler : IExceptionHandler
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
        ProblemDetails problem;

        switch (exception)
        {
            case DomainException domainEx:
                problem = new ProblemDetails
                {
                    Status = domainEx.StatusCode,
                    Title = domainEx.ErrorCode,
                    Detail = domainEx.Message,
                    Type = $"https://decorex.local/errors/{domainEx.ErrorCode.ToLowerInvariant()}",
                    Instance = httpContext.Request.Path
                };
                problem.Extensions["code"] = domainEx.ErrorCode;
                problem.Extensions["traceId"] = httpContext.TraceIdentifier;
                if (domainEx.Extensions is not null)
                {
                    foreach (var kv in domainEx.Extensions)
                    {
                        problem.Extensions[kv.Key] = kv.Value;
                    }
                }
                break;

            case UnauthorizedAccessException unauthEx:
                problem = new ProblemDetails
                {
                    Status = StatusCodes.Status403Forbidden,
                    Title = "FORBIDDEN",
                    Detail = unauthEx.Message,
                    Type = "https://decorex.local/errors/forbidden",
                    Instance = httpContext.Request.Path
                };
                problem.Extensions["code"] = "FORBIDDEN";
                problem.Extensions["traceId"] = httpContext.TraceIdentifier;
                break;

            case KeyNotFoundException notFoundEx:
                problem = new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "NOT_FOUND",
                    Detail = notFoundEx.Message,
                    Type = "https://decorex.local/errors/not_found",
                    Instance = httpContext.Request.Path
                };
                problem.Extensions["code"] = "NOT_FOUND";
                problem.Extensions["traceId"] = httpContext.TraceIdentifier;
                break;

            default:
                _logger.LogError(exception, "Unhandled error processing {Method} {Path}",
                    httpContext.Request.Method, httpContext.Request.Path);
                problem = new ProblemDetails
                {
                    Status = StatusCodes.Status500InternalServerError,
                    Title = "INTERNAL_SERVER_ERROR",
                    Detail = "An unexpected error occurred. Please retry or contact support with the traceId.",
                    Type = "https://decorex.local/errors/internal_server_error",
                    Instance = httpContext.Request.Path
                };
                problem.Extensions["code"] = "INTERNAL_SERVER_ERROR";
                problem.Extensions["traceId"] = httpContext.TraceIdentifier;
                break;
        }

        httpContext.Response.StatusCode = problem.Status ?? StatusCodes.Status500InternalServerError;
        await httpContext.Response.WriteAsJsonAsync(problem, cancellationToken);
        return true;
    }
}
