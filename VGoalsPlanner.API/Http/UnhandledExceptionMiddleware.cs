using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace VGoalsPlanner.API.Http
{
    /// <summary>
    /// Last line of defence: an exception nobody handled becomes a ProblemDetails answer instead of an empty 500 —
    /// with a stable <c>code</c> and the correlation id, so the user's report can be matched with the log entry
    /// (QA-500-NOPROBLEM). The message of the exception is exposed only in Development: elsewhere it may name internals.
    /// </summary>
    public sealed class UnhandledExceptionMiddleware(
        RequestDelegate next,
        ILogger<UnhandledExceptionMiddleware> logger,
        IHostEnvironment environment)
    {
        /// <summary>Code of every unhandled failure; clients can branch on it without parsing the text.</summary>
        public const string ErrorCode = "VTask.UnhandledError";

        // camelCase, as the rest of the API answers; ProblemDetails flattens its extensions into the root object.
        private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

        public async Task InvokeAsync(HttpContext context)
        {
            try
            {
                await next(context);
            }
            catch (Exception exception) when (!context.RequestAborted.IsCancellationRequested)
            {
                logger.LogError(
                    exception,
                    "Unhandled exception for {Method} {Path} (request {CorrelationId})",
                    context.Request.Method,
                    context.Request.Path,
                    context.TraceIdentifier);

                if (context.Response.HasStarted)
                {
                    throw;
                }

                context.Response.Clear();
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                // Clear() drops the correlation header the middleware set; the id must stay in the answer.
                context.Response.Headers[CorrelationIdMiddleware.HeaderName] = context.TraceIdentifier;

                var problem = new ProblemDetails
                {
                    Type = "about:blank",
                    Title = "Unhandled error",
                    Status = StatusCodes.Status500InternalServerError,
                    Detail = environment.IsDevelopment() ? exception.Message : null,
                    Instance = context.Request.Path
                };
                problem.Extensions["code"] = ErrorCode;
                problem.Extensions["requestId"] = context.TraceIdentifier;
                problem.Extensions["traceId"] = Activity.Current?.Id ?? context.TraceIdentifier;

                context.Response.ContentType = "application/problem+json";
                await context.Response.WriteAsync(
                    JsonSerializer.Serialize(problem, SerializerOptions),
                    context.RequestAborted);
            }
        }
    }
}
