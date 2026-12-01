using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using VGoalsPlanner.API.Http;

namespace VGoalsPlanner.Infrastructure.Tests;

/// <summary>
/// QA-500-NOPROBLEM: an unhandled exception must answer with ProblemDetails (a stable code and the correlation id),
/// never with an empty 500. Correlation ids must be taken from the caller when valid and replaced when not.
/// </summary>
public sealed class ProblemDetailsMiddlewareTests
{
    [Fact]
    public async Task Unhandled_Exception_Becomes_ProblemDetails()
    {
        var context = Request("/api/vtasks");
        var middleware = new UnhandledExceptionMiddleware(
            _ => throw new InvalidOperationException("boom"),
            NullLogger<UnhandledExceptionMiddleware>.Instance,
            Environment("Docker"));

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
        context.Response.ContentType.Should().Be("application/problem+json");

        var problem = await ReadProblemAsync(context);
        problem.GetProperty("status").GetInt32().Should().Be(500);
        problem.GetProperty("code").GetString().Should().Be(UnhandledExceptionMiddleware.ErrorCode);
        problem.GetProperty("requestId").GetString().Should().NotBeNullOrWhiteSpace();
        problem.GetProperty("traceId").GetString().Should().NotBeNullOrWhiteSpace();
        // Outside Development the message of the exception must not leak.
        if (problem.TryGetProperty("detail", out var detail))
        {
            detail.ValueKind.Should().Be(JsonValueKind.Null);
        }
    }

    [Fact]
    public async Task Unhandled_Exception_InDevelopment_KeepsTheMessage()
    {
        var context = Request("/api/vtasks");
        var middleware = new UnhandledExceptionMiddleware(
            _ => throw new InvalidOperationException("boom"),
            NullLogger<UnhandledExceptionMiddleware>.Instance,
            Environment("Development"));

        await middleware.InvokeAsync(context);

        var problem = await ReadProblemAsync(context);
        problem.GetProperty("detail").GetString().Should().Be("boom");
    }

    [Fact]
    public async Task CorrelationId_IsEchoed_WhenValid_AndReplaced_WhenNot()
    {
        var valid = await Run(header: "abc-123");
        valid.TraceIdentifier.Should().Be("abc-123");
        valid.Response.Headers["X-Request-Id"].ToString().Should().Be("abc-123");

        var invalid = await Run(header: "not valid!");
        invalid.TraceIdentifier.Should().MatchRegex("^[0-9a-f]{32}$");
        invalid.Response.Headers["X-Request-Id"].ToString().Should().Be(invalid.TraceIdentifier);
    }

    private static async Task<HttpContext> Run(string? header)
    {
        var context = Request("/api/vtasks");
        if (header != null)
        {
            context.Request.Headers["X-Request-Id"] = header;
        }

        var middleware = new CorrelationIdMiddleware(_ => Task.CompletedTask);
        await middleware.InvokeAsync(context);
        return context;
    }

    private static DefaultHttpContext Request(string path)
    {
        var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Path = path;
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static async Task<JsonElement> ReadProblemAsync(HttpContext context)
    {
        context.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(context.Response.Body);
        return document.RootElement.Clone();
    }

    private static IHostEnvironment Environment(string name) => new FakeEnvironment { EnvironmentName = name };

    private sealed class FakeEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Docker";
        public string ApplicationName { get; set; } = "VGoalsPlanner.API";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
