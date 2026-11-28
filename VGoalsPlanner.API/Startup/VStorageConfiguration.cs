using VGoalsPlanner.API.Auth;
using VGoalsPlanner.API.Options;
using VGoalsPlanner.Application.Abstractions.Services;
using VGoalsPlanner.Infrastructure.Storage;
using VStorage.Client.Auth;

namespace VGoalsPlanner.API.Startup
{
    public static class VStorageConfiguration
    {
        /// <summary>
        /// Вложения задач в VStorage. Транспорт, обмен токена, ретраи и таймауты принадлежат SDK
        /// (VStorage.Client.Auth); здесь добавляются имя bucket'а и адаптер над клиентом SDK. Если раздел "VStorage"
        /// не заполнен, приложение стартует как обычно, а операции с вложениями отвечают
        /// "хранилище недоступно или не настроено".
        /// </summary>
        public static IServiceCollection AddVStorage(this IServiceCollection services, IConfiguration configuration)
        {
            services.AddMemoryCache();
            services.Configure<VStorageOptions>(configuration.GetSection(VStorageOptions.SectionName));
            services.Configure<AttachmentOptions>(configuration.GetSection(AttachmentOptions.SectionName));

            // SDK читает раздел "VStorage"; адреса realm по-прежнему лежат в "Authentication".
            services.AddVStorageClientWithUserTokens(configuration, options =>
            {
                if (string.IsNullOrWhiteSpace(options.Authority))
                {
                    options.Authority = configuration["Authentication:Authority"] ?? string.Empty;
                }

                if (string.IsNullOrWhiteSpace(options.InternalAuthority))
                {
                    options.InternalAuthority = configuration["Authentication:InternalAuthority"];
                }
            });

            services.AddSingleton<IUserAccessTokenAccessor, HttpUserAccessTokenAccessor>();
            services.AddTransient<IFileStorage, VStorageFileStorage>();

            return services;
        }
    }
}
