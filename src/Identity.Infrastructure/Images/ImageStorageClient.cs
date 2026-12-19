using Azure.Storage.Blobs;
using Identity.Application.Features.Images;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Identity.Infrastructure.Images;

/// <summary>Creates the configured private image container client for an enabled host.</summary>
public static class ImageStorageClient
{
    /// <summary>Validates image storage settings and creates a client without modifying the container.</summary>
    /// <param name="configuration">The host configuration.</param>
    /// <param name="environment">The host environment.</param>
    /// <returns>The configured image container client.</returns>
    public static BlobContainerClient Create(IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        var uriValue = configuration["Images:ServiceUri"];
        Uri? uri = null;
        if (!string.IsNullOrWhiteSpace(uriValue) && !Uri.TryCreate(uriValue, UriKind.Absolute, out uri))
            throw new InvalidOperationException("Images:ServiceUri must be an absolute storage account URI.");
        var azuriteValue = configuration["Images:UseAzurite"];
        var useAzurite = false;
        if (azuriteValue is not null && !bool.TryParse(azuriteValue, out useAzurite))
            throw new InvalidOperationException("Images:UseAzurite must be true or false.");
        return ImageContainerFactory.Create(environment.IsDevelopment(), useAzurite,
            uri, configuration["Images:ManagedIdentityClientId"]);
    }

    /// <summary>Registers image operations and the mandatory recovery host.</summary>
    /// <param name="services">The service collection containing the API database registration.</param>
    /// <param name="container">The private image container client.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddImageStorage(this IServiceCollection services, BlobContainerClient container)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(container);
        services.AddSingleton(container);
        services.AddSingleton<ImageBlobStore>();
        services.AddSingleton<ImageUploadProcessor>();
        services.AddScoped<SqlImageAccessStore>();
        services.AddScoped<SqlImageMutationStore>();
        services.AddScoped<SqlImagePendingStore>();
        services.AddScoped<IImagePendingStore>(provider => provider.GetRequiredService<SqlImagePendingStore>());
        services.AddScoped<IImageService, ImageService>();
        services.AddHostedService<ImageRecoveryHostedService>();
        return services;
    }
}
