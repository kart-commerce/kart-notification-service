using System.Diagnostics;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Kart.Notification.Application.Common.Behaviours;

/// <summary>
/// observability-standards.md: every command gets a structured Information log on completion,
/// tagged with its own name and duration. Exceptions are intentionally left unlogged here and
/// rethrown as-is - logged once, at the true boundary (the Api layer's global exception handler
/// wired via `Kart.Shared.ErrorHandling`), not duplicated at every pipeline layer.
///
/// Checkpoint-logging taxonomy stage 3 ("&lt;Command&gt;HandlerStarted", first line inside
/// Handle()) generalized here rather than duplicated in every handler - this behavior already
/// wraps every MediatR request, so it's the one place that's true by construction instead of by
/// every handler author remembering to add it (mirrors kart-identity-service's own
/// LoggingBehaviour).
/// </summary>
public sealed class LoggingBehaviour<TRequest, TResponse>(ILogger<LoggingBehaviour<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        var requestName = typeof(TRequest).Name;
        var stopwatch = Stopwatch.StartNew();

        logger.LogInformation(
            "Stage {Stage}: {RequestName} handler started",
            $"{requestName}HandlerStarted",
            requestName);

        var response = await next();

        logger.LogInformation(
            "Stage {Stage}: {RequestName} completed in {ElapsedMilliseconds}ms",
            $"{requestName}Completed",
            requestName,
            stopwatch.ElapsedMilliseconds);

        return response;
    }
}
