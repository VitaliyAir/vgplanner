using System.Text.RegularExpressions;

namespace VGoalsPlanner.API.Http
{
    /// <summary>
    /// Assigns every request a correlation id: the valid <c>X-Request-Id</c> of the caller, or a new one. The id becomes
    /// the trace identifier, is returned in the response and is pushed into the log scope, so an error a user reports
    /// can be found in the log by one string (SN-27 / P3).
    /// </summary>
    public sealed partial class CorrelationIdMiddleware(RequestDelegate next)
    {
        public const string HeaderName = "X-Request-Id";

        public async Task InvokeAsync(HttpContext context)
        {
            var incoming = context.Request.Headers[HeaderName].ToString();
            var correlationId = IsValid(incoming) ? incoming : Guid.NewGuid().ToString("N");

            context.TraceIdentifier = correlationId;
            // Set right away (not in OnStarting): the id must survive a response that an error handler rewrites.
            context.Response.Headers[HeaderName] = correlationId;

            var logger = context.RequestServices.GetRequiredService<ILogger<CorrelationIdMiddleware>>();
            using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
            {
                await next(context);
            }
        }

        // Only short, log-safe ids are accepted from callers; anything else is replaced.
        private static bool IsValid(string? value) =>
            value is { Length: > 0 and <= 64 } && AllowedCharacters().IsMatch(value);

        [GeneratedRegex("^[A-Za-z0-9._-]+$")]
        private static partial Regex AllowedCharacters();
    }
}
