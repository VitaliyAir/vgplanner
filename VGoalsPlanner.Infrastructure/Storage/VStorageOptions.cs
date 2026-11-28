namespace VGoalsPlanner.Infrastructure.Storage
{
    /// <summary>
    /// Настройки хранилища вложений, раздел "VStorage" (его же читает SDK). Здесь только то, чем SDK не владеет:
    /// имя bucket'а пользователя.
    /// </summary>
    public sealed class VStorageOptions
    {
        public const string SectionName = "VStorage";

        /// <summary>Имя bucket'а пользователя; находится или создаётся идемпотентно при первом обращении.</summary>
        public string BucketName { get; set; } = "vgplanner-attachments";
    }
}
