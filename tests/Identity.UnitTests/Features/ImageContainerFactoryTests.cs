using Identity.Infrastructure.Images;
using Xunit;

namespace Identity.UnitTests.Features;

/// <summary>Verifies safe configuration of the private image storage client.</summary>
public sealed class ImageContainerFactoryTests
{
    /// <summary>Azurite is limited to Development and does not accept Azure identity settings.</summary>
    [Fact]
    public void AzuriteIsDevelopmentOnly()
    {
        var client = ImageContainerFactory.Create(true, true, null, null);
        Assert.Equal("http", client.Uri.Scheme);
        Assert.Equal("127.0.0.1", client.Uri.Host);
        Assert.EndsWith("/images", client.Uri.AbsolutePath);
        Assert.Throws<InvalidOperationException>(() => ImageContainerFactory.Create(false, true, null, null));
        Assert.Throws<InvalidOperationException>(() => ImageContainerFactory.Create(true, true,
            new Uri("https://example.blob.core.windows.net"), null));
        Assert.Throws<InvalidOperationException>(() => ImageContainerFactory.Create(true, true, null, Guid.NewGuid().ToString()));
    }

    /// <summary>Azure clients use an account HTTPS origin and a validated managed identity selection.</summary>
    [Fact]
    public void AzureStorageUsesThePrivateContainer()
    {
        var client = ImageContainerFactory.Create(false, false, new Uri("https://example.blob.core.windows.net"), null);
        Assert.Equal("https://example.blob.core.windows.net/images", client.Uri.AbsoluteUri);
        Assert.Throws<ArgumentException>(() => ImageContainerFactory.Create(false, false,
            new Uri("https://example.blob.core.windows.net"), "not-a-client-id"));
    }

    /// <summary>Rejects origins that could target a non-storage service or include embedded credentials.</summary>
    /// <param name="value">The invalid Blob service URI.</param>
    [Theory]
    [InlineData("http://example.blob.core.windows.net")]
    [InlineData("https://example.blob.core.windows.net:444")]
    [InlineData("https://example.blob.core.windows.net/path")]
    [InlineData("https://example.blob.core.windows.net?token=example")]
    [InlineData("https://example.blob.core.windows.net.attacker.invalid")]
    [InlineData("https://one.two.blob.core.windows.net")]
    public void RejectsInvalidAzureOrigins(string value) =>
        Assert.Throws<ArgumentException>(() => ImageContainerFactory.Create(false, false, new Uri(value), null));
}
