using System.Net;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VGoalsPlanner.Application.Abstractions.Services;
using VGoalsPlanner.Domain.Abstractions;
using VGoalsPlanner.Domain.Errors;
using VStorage.Client;
using VStorage.Client.Models;

namespace VGoalsPlanner.Infrastructure.Storage
{
    /// <summary>
    /// Вложения в VStorage через ClientSDK: у каждого пользователя свой bucket, объекты private, тела передаются потоком.
    /// Порт и его ошибки не меняются (ADR-6); исключение SDK превращается в доменную ошибку здесь, поэтому выше
    /// Infrastructure типов VStorage нет. `412` больше не «хранилище недоступно»: загрузка повторяется без
    /// предусловия, а `409 key-exists` даёт доменный конфликт.
    /// </summary>
    public sealed class VStorageFileStorage(
        VStorageClient client,
        IOptions<VStorageOptions> options,
        IMemoryCache cache,
        ICurrentUserService currentUser,
        ILogger<VStorageFileStorage> logger) : IFileStorage
    {
        private const int BucketCacheHours = 1;

        private static readonly Error TooLarge = new("VTask.AttachmentTooLarge", "Файл слишком большой для хранилища");

        private static readonly Error MissingInStorage =
            new("VTask.AttachmentNotFound", "Файл вложения не найден в хранилище");

        private string BucketCacheKey => $"vstorage-bucket:{currentUser.UserId}";

        public async Task<Result<Guid>> UploadAsync(
            string key, string fileName, Stream content, string contentType, long? contentLength, CancellationToken cancellationToken)
        {
            // A 412 means the key already holds something; the retry without a precondition tells identical content (200)
            // from other content (409). That needs the body again, so a stream that cannot be rewound keeps the outcome
            // of the first attempt: a 412 is then reported as the domain conflict instead of "storage unavailable".
            var canRetry = content.CanSeek;
            var startPosition = canRetry ? content.Position : 0;

            try
            {
                var bucketId = await BucketIdAsync(cancellationToken);
                try
                {
                    var first = await UploadAsync(bucketId, key, fileName, content, contentType, contentLength,
                        canRetry ? UploadPrecondition.IfNoneMatch() : UploadPrecondition.None, cancellationToken);
                    return first.Object.Id;
                }
                catch (VStorageException exception) when (canRetry && exception.Status == (int)HttpStatusCode.PreconditionFailed)
                {
                    logger.LogInformation(
                        "VStorage upload of {Key} answered 412: retrying without the precondition", key);
                    content.Seek(startPosition, SeekOrigin.Begin);
                    var retry = await UploadAsync(bucketId, key, fileName, content, contentType, contentLength,
                        UploadPrecondition.None, cancellationToken);
                    return retry.Object.Id;
                }
            }
            catch (VStorageException exception)
            {
                return Result.Failure<Guid>(Translate(exception, StorageOperation.Upload, key));
            }
        }

        public async Task<Result<Stream>> OpenReadAsync(Guid objectId, CancellationToken cancellationToken)
        {
            try
            {
                var content = await client.Objects.OpenReadAsync(objectId, cancellationToken);
                return new OwnedStream(content);
            }
            catch (VStorageException exception)
            {
                return Result.Failure<Stream>(Translate(exception, StorageOperation.Read, objectId.ToString()));
            }
        }

        public async Task<Result> DeleteAsync(Guid objectId, CancellationToken cancellationToken)
        {
            try
            {
                await client.Objects.DeleteAsync(objectId, cancellationToken);
                return Result.Success();
            }
            catch (VStorageException exception) when (exception.Status == (int)HttpStatusCode.NotFound)
            {
                // Отсутствие объекта — не ошибка (порт обещает это).
                return Result.Success();
            }
            catch (VStorageException exception)
            {
                return Result.Failure(Translate(exception, StorageOperation.Delete, objectId.ToString()));
            }
        }

        private Task<UploadResult> UploadAsync(
            Guid bucketId, string key, string fileName, Stream content, string contentType, long? contentLength,
            UploadPrecondition precondition, CancellationToken cancellationToken) =>
            client.Objects.UploadAsync(
                bucketId,
                new UploadRequest
                {
                    Content = content,
                    Key = key,
                    Visibility = Visibility.Private,
                    ContentType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType,
                    FileName = fileName,
                    ContentLength = contentLength,
                    Precondition = precondition
                },
                cancellationToken);

        /// <summary>
        /// Bucket пользователя: <c>PUT /buckets/{name}</c> находит или создаёт его одним идемпотентным вызовом (ADR-7),
        /// поэтому гонки «список → создание» больше нет.
        /// </summary>
        private async Task<Guid> BucketIdAsync(CancellationToken cancellationToken)
        {
            if (currentUser.UserId != Guid.Empty
                && cache.TryGetValue(BucketCacheKey, out Guid cached)
                && cached != Guid.Empty)
            {
                return cached;
            }

            var ensured = await client.Buckets.EnsureBucketAsync(
                options.Value.BucketName,
                cancellationToken: cancellationToken);

            if (ensured.Created)
            {
                logger.LogInformation(
                    "Created the VStorage bucket {Bucket} ({BucketId}) for {User}",
                    options.Value.BucketName, ensured.Bucket.Id, currentUser.UserName);
            }

            cache.Set(BucketCacheKey, ensured.Bucket.Id, TimeSpan.FromHours(BucketCacheHours));
            return ensured.Bucket.Id;
        }

        /// <summary>
        /// Матрица ADR-6: код ответа решает, HTTP-статус — запасной вариант. Ошибки SDK, не связанные с настройкой,
        /// логируются с code и requestId (тело ответа SDK не отдаёт).
        /// </summary>
        private Error Translate(VStorageException exception, StorageOperation operation, string subject)
        {
            if (exception is VStorageConfigurationException)
            {
                logger.LogWarning("VStorage is not configured: {Message}", exception.Message);
                return VTaskErrors.StorageUnavailable;
            }

            if (exception is VStorageUnavailableException)
            {
                logger.LogError(exception, "VStorage {Operation} {Subject} failed", operation, subject);
                return VTaskErrors.StorageUnavailable;
            }

            logger.LogWarning(
                "VStorage {Operation} {Subject} answered {Status} {Code}: {Detail} (request {RequestId})",
                operation, subject, exception.Status, exception.Error.Code, exception.Error.Detail,
                exception.Error.RequestId);

            if (exception.Status == (int)HttpStatusCode.NotFound && operation == StorageOperation.Upload)
            {
                // bucket мог быть удалён — в следующий раз найдём или создадим заново.
                cache.Remove(BucketCacheKey);
            }

            return exception.Status switch
            {
                (int)HttpStatusCode.Unauthorized => VTaskErrors.StorageUnavailable,
                (int)HttpStatusCode.Forbidden => VTaskErrors.StorageForbidden,
                (int)HttpStatusCode.NotFound when operation == StorageOperation.Read => MissingInStorage,
                (int)HttpStatusCode.PreconditionFailed => VTaskErrors.AttachmentKeyTaken,
                (int)HttpStatusCode.Conflict when operation == StorageOperation.Upload => VTaskErrors.AttachmentKeyTaken,
                (int)HttpStatusCode.RequestEntityTooLarge => TooLarge,
                _ => VTaskErrors.StorageUnavailable
            };
        }

        private enum StorageOperation
        {
            Upload,
            Read,
            Delete
        }

        /// <summary>
        /// Тело открытого вложения; при Dispose закрывает и поток, и ответ SDK (<see cref="ObjectContent"/>), иначе
        /// вызывающий освободил бы только одно из двух.
        /// </summary>
        private sealed class OwnedStream(ObjectContent content) : Stream
        {
            private readonly Stream _inner = content.Content;
            private bool _disposed;

            public override bool CanRead => _inner.CanRead;

            public override bool CanSeek => _inner.CanSeek;

            public override bool CanWrite => false;

            public override long Length => _inner.Length;

            public override long Position
            {
                get => _inner.Position;
                set => _inner.Position = value;
            }

            public override void Flush() => _inner.Flush();

            public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
                _inner.ReadAsync(buffer, offset, count, cancellationToken);

            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
                _inner.ReadAsync(buffer, cancellationToken);

            public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing && !_disposed)
                {
                    _disposed = true;
                    _inner.Dispose();
                    content.Dispose();
                }

                base.Dispose(disposing);
            }

            public override async ValueTask DisposeAsync()
            {
                if (!_disposed)
                {
                    _disposed = true;
                    await _inner.DisposeAsync().ConfigureAwait(false);
                    await content.DisposeAsync().ConfigureAwait(false);
                }

                await base.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
