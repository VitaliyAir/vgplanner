using System.Text.Json;
using VGoalsPlanner.Domain.Abstractions;
using VGoalsPlanner.Infrastructure.Storage;

namespace VGoalsPlanner.Infrastructure.Tests;

/// <summary>
/// SN-29: the error matrix of both consumers — one row per ProblemDetails code, the same rows in VLibrary and
/// VGoalsPlanner. The test maps every supported row through <see cref="StorageFailureMap"/> and writes the result as
/// JSON, so the parity script can compare the two consumers. A row this consumer cannot reach (no such call) must be
/// marked <see cref="ErrorClass.NotApplicable"/> and names the reason.
/// </summary>
public sealed class ParityMatrixTests
{
    internal enum ErrorClass
    {
        NotFound,
        Forbidden,
        Conflict,
        TooLarge,
        Unavailable,
        InvalidRequest,

        /// <summary>The consumer never makes this call, so the code cannot reach its mapping.</summary>
        NotApplicable
    }

    /// <summary>One row of the matrix.</summary>
    /// <param name="Code">ProblemDetails <c>code</c>, as the API sends it.</param>
    /// <param name="Status">HTTP status of the answer.</param>
    /// <param name="Operation">Canonical call name: read, upload, link, list, rename, delete or none.</param>
    /// <param name="Expected">Class of the domain error; NotApplicable when this consumer never makes the call.</param>
    /// <param name="Reason">Which ADR-6 line allows it, or why the row is out of this consumer's surface.</param>
    internal sealed record Row(string Code, int Status, string Operation, ErrorClass Expected, string Reason);

    /// <summary>
    /// The matrix of ADR-6 as this consumer sees it: attachments are uploaded, read and deleted, so the rows of
    /// rename, listing and links are marked not applicable with the reason.
    /// </summary>
    private static readonly Row[] Rows =
    [
        new("not-found", 404, "read", ErrorClass.NotFound, "attachment content of a missing object"),
        new("not-found", 404, "link", ErrorClass.NotApplicable, "there is no download link in this consumer"),
        new("not-found", 404, "upload", ErrorClass.Unavailable, "bucket is gone: cache reset, ensure on the next call"),
        new("not-found", 404, "list", ErrorClass.NotApplicable, "attachments are not listed through the storage"),
        new("forbidden", 403, "upload", ErrorClass.Forbidden, "no bucket-creator role"),
        new("forbidden", 403, "read", ErrorClass.Forbidden, "no access to the object"),
        new("key-exists", 409, "upload", ErrorClass.Conflict, "same key, other content"),
        new("key-exists", 409, "rename", ErrorClass.NotApplicable, "attachments are never renamed"),
        new("precondition-failed", 412, "upload", ErrorClass.Conflict, "a repeat without the precondition is tried first"),
        new("too-large", 413, "upload", ErrorClass.TooLarge, "upload over the limit"),
        new("quota-exceeded", 413, "upload", ErrorClass.TooLarge, "quota, same 413 (OQ-04)"),
        new("invalid-bucket-name", 400, "upload", ErrorClass.InvalidRequest, "request rejected, not an outage"),
        new("invalid-cursor", 400, "list", ErrorClass.NotApplicable, "no cursor pagination here"),
        new("concurrent-update", 409, "upload", ErrorClass.Conflict, "409 without a specific meaning"),
        new("bucket-name-taken", 409, "none", ErrorClass.NotApplicable, "EnsureBucketAsync is idempotent (ADR-7)"),
        new("already-member", 409, "none", ErrorClass.NotApplicable, "members API is not used"),
        new("user-not-found", 404, "none", ErrorClass.NotApplicable, "users lookup is not used"),
        new("expired", 410, "none", ErrorClass.NotApplicable, "share links are not used"),
        new("exhausted", 410, "none", ErrorClass.NotApplicable, "share links are not used")
    ];

    [Fact]
    public void EveryMatrixRow_MapsToTheExpectedErrorClass()
    {
        var failures = new List<string>();
        var results = new SortedDictionary<string, string>(StringComparer.Ordinal);

        foreach (var row in Rows)
        {
            var key = $"{row.Code}/{row.Operation}";
            var supported = TryMap(row.Operation, out var operation);

            if (!supported)
            {
                if (row.Expected != ErrorClass.NotApplicable)
                {
                    failures.Add($"{key}: expected {row.Expected}, but this consumer makes no such call");
                }

                results[key] = nameof(ErrorClass.NotApplicable);
                continue;
            }

            if (row.Expected == ErrorClass.NotApplicable)
            {
                failures.Add($"{key}: marked not applicable, but this consumer does make the call ({row.Reason})");
                results[key] = nameof(ErrorClass.NotApplicable);
                continue;
            }

            var error = StorageFailureMap.Map(row.Status, operation);
            var actual = Classify(error);
            results[key] = actual.ToString();

            if (actual != row.Expected)
            {
                failures.Add($"{key}: expected {row.Expected}, got {actual} ({error.Code})");
            }
        }

        WriteResults("vgplanner", results);

        failures.Should().BeEmpty();
    }

    private static bool TryMap(string operation, out StorageOperation mapped)
    {
        switch (operation)
        {
            case "read": mapped = StorageOperation.Read; return true;
            case "upload": mapped = StorageOperation.Upload; return true;
            case "delete": mapped = StorageOperation.Delete; return true;
            default: mapped = default; return false;
        }
    }

    private static ErrorClass Classify(Error error) => error.Code switch
    {
        "VTask.AttachmentNotFound" => ErrorClass.NotFound,
        "VTask.StorageForbidden" => ErrorClass.Forbidden,
        "VTask.AttachmentKeyTaken" or "VTask.StorageConflict" => ErrorClass.Conflict,
        "VTask.AttachmentTooLarge" => ErrorClass.TooLarge,
        "VTask.StorageInvalidRequest" => ErrorClass.InvalidRequest,
        _ => ErrorClass.Unavailable
    };

    /// <summary>Writes the mapped classes, for the parity script (ai/tests/tools/verify-parity.ps1).</summary>
    private static void WriteResults(string consumer, SortedDictionary<string, string> results)
    {
        var directory = Environment.GetEnvironmentVariable("PARITY_OUT");
        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = Path.GetTempPath();
        }

        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"parity-{consumer}.json");
        File.WriteAllText(path, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
    }
}
