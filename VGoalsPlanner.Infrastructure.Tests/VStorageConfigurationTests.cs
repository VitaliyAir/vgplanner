using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using VGoalsPlanner.API.Startup;
using VStorage.Client;

namespace VGoalsPlanner.Infrastructure.Tests;

/// <summary>
/// Регистрация хранилища: адреса realm и флаг <c>RequireHttpsMetadata</c> берутся из "Authentication", иначе SDK
/// отвергает http-эндпоинт токена Development/Docker и любое обращение падает как «не настроено» (BUG-02).
/// </summary>
public sealed class VStorageConfigurationTests
{
    [Fact]
    public void AddVStorage_CopiesRequireHttpsMetadataFromAuthentication()
    {
        var configuration = Configuration(new Dictionary<string, string?>
        {
            ["Authentication:Authority"] = "http://localhost:8083/realms/VEco",
            ["Authentication:RequireHttpsMetadata"] = "false",
            ["VStorage:BaseUrl"] = "http://localhost:5190"
        });

        var options = Resolve(configuration);

        options.RequireHttpsMetadata.Should().BeFalse();
        options.Authority.Should().Be("http://localhost:8083/realms/VEco");
        options.BaseUrl.Should().Be("http://localhost:5190");
    }

    [Fact]
    public void AddVStorage_WithoutAuthenticationFlag_KeepsSdkDefault()
    {
        var configuration = Configuration(new Dictionary<string, string?>
        {
            ["Authentication:Authority"] = "https://keycloak.example/realms/VEco",
            ["VStorage:BaseUrl"] = "https://storage.example"
        });

        var options = Resolve(configuration);

        options.RequireHttpsMetadata.Should().BeTrue();
    }

    private static VStorageClientOptions Resolve(IConfiguration configuration)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddVStorage(configuration);

        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<VStorageClientOptions>>().Value;
    }

    private static IConfiguration Configuration(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();
}
