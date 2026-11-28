using System.Net;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using VGoalsPlanner.Application.Abstractions.Services;
using VGoalsPlanner.Domain.Errors;
using VGoalsPlanner.Infrastructure.Storage;
using VStorage.Client;
using VStorage.Client.Testing;

namespace VGoalsPlanner.Infrastructure.Tests;

/// <summary>
/// <see cref="VStorageFileStorage"/> поверх in-memory двойника SDK: порт не меняется, а каждый ответ VStorage даёт ту же
/// доменную ошибку, что и до миграции (матрица ADR-6). Отдельно зафиксировано главное исправление MIG-2: `412` больше
/// не превращается в «хранилище недоступно».
/// </summary>
public sealed class VStorageFileStorageTests
{
    private const string BucketName = "vgplanner-attachments";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Upload_NewKey_ReturnsObjectId()
    {
        var (storage, _) = Create();

        var result = await storage.UploadAsync("task/1/a", "a.pdf", Body("pdf"), "application/pdf", 3, Ct);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().NotBe(Guid.Empty);
    }

    [Fact]
    public async Task Upload_SameContentAtSameKey_IsIdempotent()
    {
        var (storage, _) = Create();
        var first = await storage.UploadAsync("task/1/a", "a.pdf", Body("same"), "application/pdf", 4, Ct);

        var second = await storage.UploadAsync("task/1/a", "a.pdf", Body("same"), "application/pdf", 4, Ct);

        second.IsSuccess.Should().BeTrue();
        second.Value.Should().Be(first.Value);
    }

    [Fact]
    public async Task Upload_OtherContentAtSameKey_IsKeyTaken()
    {
        var (storage, _) = Create();
        await storage.UploadAsync("task/1/a", "a.pdf", Body("first"), "application/pdf", 5, Ct);

        var result = await storage.UploadAsync("task/1/a", "a.pdf", Body("second"), "application/pdf", 6, Ct);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(VTaskErrors.AttachmentKeyTaken);
    }

    [Fact]
    public async Task Upload_PreconditionFailed_IsRetriedWithoutPrecondition()
    {
        var (storage, storageDouble) = Create();
        // Первый ответ — 412 (так ведёт себя VStorage, если ключ уже есть); повтор без предусловия должен пройти.
        storageDouble.FailNext(HttpStatusCode.PreconditionFailed, "PUT", "objects");

        var result = await storage.UploadAsync("task/1/a", "a.pdf", Body("payload"), "application/pdf", 7, Ct);

        result.IsSuccess.Should().BeTrue();
        result.Error.Should().NotBe(VTaskErrors.StorageUnavailable);
    }

    [Fact]
    public async Task Upload_NonSeekableStreamWith412_IsKeyTakenNotUnavailable()
    {
        var (storage, storageDouble) = Create();
        storageDouble.FailNext(HttpStatusCode.PreconditionFailed, "PUT", "objects");

        var result = await storage.UploadAsync(
            "task/1/a", "a.pdf", new NonSeekableStream(Body("payload")), "application/pdf", 7, Ct);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(VTaskErrors.AttachmentKeyTaken);
    }

    [Fact]
    public async Task Upload_OverLimit_IsAttachmentTooLarge()
    {
        var (storage, _) = Create(new InMemoryVStorageOptions { MaxUploadBytes = 8 });

        var result = await storage.UploadAsync("task/1/big", "big.pdf", Body("0123456789"), "application/pdf", 10, Ct);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("VTask.AttachmentTooLarge");
    }

    [Fact]
    public async Task Upload_ForbiddenBucket_IsStorageForbidden()
    {
        var (storage, storageDouble) = Create();
        storageDouble.FailNext(HttpStatusCode.Forbidden, "PUT", "buckets");

        var result = await storage.UploadAsync("task/1/a", "a.pdf", Body("pdf"), "application/pdf", 3, Ct);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(VTaskErrors.StorageForbidden);
    }

    [Fact]
    public async Task Upload_TransportFailure_IsStorageUnavailable()
    {
        var (storage, storageDouble) = Create();
        storageDouble.ThrowOnRequest = true;

        var result = await storage.UploadAsync("task/1/a", "a.pdf", Body("pdf"), "application/pdf", 3, Ct);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(VTaskErrors.StorageUnavailable);
    }

    [Fact]
    public async Task OpenRead_ExistingObject_ReturnsContent()
    {
        var (storage, _) = Create();
        var uploaded = await storage.UploadAsync("task/1/a", "a.pdf", Body("content"), "application/pdf", 7, Ct);

        var opened = await storage.OpenReadAsync(uploaded.Value, Ct);

        opened.IsSuccess.Should().BeTrue();
        await using var stream = opened.Value;
        using var reader = new StreamReader(stream);
        (await reader.ReadToEndAsync(Ct)).Should().Be("content");
    }

    [Fact]
    public async Task OpenRead_MissingObject_IsAttachmentNotFound()
    {
        var (storage, _) = Create();

        var result = await storage.OpenReadAsync(Guid.NewGuid(), Ct);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("VTask.AttachmentNotFound");
    }

    [Fact]
    public async Task Delete_MissingObject_CountsAsDeleted()
    {
        var (storage, _) = Create();

        var result = await storage.DeleteAsync(Guid.NewGuid(), Ct);

        result.IsSuccess.Should().BeTrue();
    }

    private static (VStorageFileStorage Storage, InMemoryVStorage Double) Create(InMemoryVStorageOptions? options = null)
    {
        var storageDouble = new InMemoryVStorage(options: options);
        var provider = new ServiceCollection()
            .AddLogging()
            .AddVStorageClientTesting(storageDouble)
            .BuildServiceProvider();

        var storage = new VStorageFileStorage(
            provider.GetRequiredService<VStorageClient>(),
            Options.Create(new VStorageOptions { BucketName = BucketName }),
            new MemoryCache(new MemoryCacheOptions()),
            new StubCurrentUser(),
            NullLogger<VStorageFileStorage>.Instance);

        return (storage, storageDouble);
    }

    private static MemoryStream Body(string text) => new(System.Text.Encoding.UTF8.GetBytes(text));

    /// <summary>Поток, который нельзя перемотать: повтор загрузки невозможен (так приходит тело HTTP-запроса).</summary>
    private sealed class NonSeekableStream(Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer, cancellationToken);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            inner.ReadAsync(buffer, offset, count, cancellationToken);

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>Текущий пользователь запроса, как его видит адаптер.</summary>
    private sealed class StubCurrentUser : ICurrentUserService
    {
        public Guid UserId => Guid.Parse("3f5c1a2e-0000-0000-0000-000000000002");

        public string UserName => "test-user";

        public string? AccessToken => "user-access-token";
    }
}
