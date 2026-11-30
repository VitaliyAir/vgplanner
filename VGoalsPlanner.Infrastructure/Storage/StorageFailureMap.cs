using System.Net;
using VGoalsPlanner.Domain.Abstractions;
using VGoalsPlanner.Domain.Errors;
using VStorage.Client;

namespace VGoalsPlanner.Infrastructure.Storage
{
    /// <summary>Вызов SDK, из которого пришла ошибка: от него зависит смысл статуса.</summary>
    internal enum StorageOperation
    {
        Upload,
        Read,
        Delete
    }

    /// <summary>
    /// Единственное место, где ответ VStorage превращается в доменную ошибку (матрица ADR-6). Специально чистая: тест
    /// паритета (SN-29) прогоняет её по всем 13 кодам ProblemDetails и сравнивает класс ошибки с VLibrary. Сброс кэша
    /// bucket'а и логирование остаются в адаптере — это побочные эффекты, а не маппинг.
    /// </summary>
    internal static class StorageFailureMap
    {
        private static readonly Error TooLarge = new("VTask.AttachmentTooLarge", "Файл слишком большой для хранилища");

        private static readonly Error MissingInStorage =
            new("VTask.AttachmentNotFound", "Файл вложения не найден в хранилище");

        /// <summary>Маппинг неудачного вызова по HTTP-статусу; null — ответа не было.</summary>
        /// <param name="status">HTTP-статус ответа.</param>
        /// <param name="operation">Вызов, который завершился ошибкой.</param>
        /// <returns>Доменная ошибка порта.</returns>
        internal static Error Map(int? status, StorageOperation operation)
        {
            if (status is not { } code)
            {
                return VTaskErrors.StorageUnavailable;
            }

            return code switch
            {
                (int)HttpStatusCode.Unauthorized => VTaskErrors.StorageUnavailable,
                (int)HttpStatusCode.Forbidden => VTaskErrors.StorageForbidden,
                (int)HttpStatusCode.NotFound => operation == StorageOperation.Read
                    ? MissingInStorage
                    : VTaskErrors.StorageUnavailable,
                (int)HttpStatusCode.Conflict => operation == StorageOperation.Upload
                    ? VTaskErrors.AttachmentKeyTaken
                    : VTaskErrors.StorageConflict,
                // Повтор без предусловия делает адаптер; сюда 412 доходит, только если повтор тоже не прошёл.
                (int)HttpStatusCode.PreconditionFailed => VTaskErrors.AttachmentKeyTaken,
                (int)HttpStatusCode.RequestEntityTooLarge => TooLarge,
                (int)HttpStatusCode.BadRequest or (int)HttpStatusCode.UnprocessableEntity =>
                    VTaskErrors.StorageInvalidRequest,
                _ => VTaskErrors.StorageUnavailable
            };
        }

        /// <summary>Перегрузка для адаптера, который уже держит исключение SDK.</summary>
        internal static Error Map(VStorageException exception, StorageOperation operation) =>
            Map(exception.Status, operation);
    }
}
