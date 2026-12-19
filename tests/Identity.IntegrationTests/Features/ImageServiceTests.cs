using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Identity.Application.Features.Images;
using Identity.Infrastructure.Images;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;
using Testcontainers.Azurite;
using Xunit;

namespace Identity.IntegrationTests.Features;

/// <summary>Exercises image service authorization, staging, and recovery with SQL Server and Azurite.</summary>
/// <param name="fixture">The SQL Server fixture.</param>
[Collection(DatabaseCollection.Name)]
public sealed class ImageServiceTests(DatabaseFixture fixture)
{
    /// <summary>Durable uploads recover from a busy slot and organization mutations enforce membership and versions.</summary>
    [Fact]
    public async Task ChangesAndReadsPrivateImages()
    {
        await using var azurite = new AzuriteBuilder(
            "mcr.microsoft.com/azure-storage/azurite:3.38.0@sha256:c26024d62bf4a5b88a40968afd217234c00e1fc9a4790dc6105d1ca7979f6eec").Build();
        await azurite.StartAsync();
        var container = new BlobContainerClient(azurite.GetConnectionString(), "images");
        await container.CreateAsync();
        var connection = new SqlConnectionStringBuilder(fixture.ConnectionString)
        {
            InitialCatalog = $"IdentityImageService_{Guid.NewGuid():N}"
        };
        var options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseSqlServer(connection.ConnectionString, sql => sql.MigrationsHistoryTable(IdentityDbContext.MigrationsHistoryTable))
            .Options;
        await using var db = new IdentityDbContext(options);
        try
        {
            await db.Database.MigrateAsync();
            var user = Guid.NewGuid();
            var member = Guid.NewGuid();
            var organization = Guid.NewGuid();
            const string issuer = "https://issuer.example.invalid/";
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                EXEC dbo.usp_CreateStandaloneUser @UserId={user}, @Email={"owner@example.invalid"}, @NormalizedEmail={"OWNER@EXAMPLE.INVALID"};
                EXEC dbo.usp_CreateOrganization @UserId={user}, @OrganizationId={organization},
                    @OrganizationName={"Image test"}, @MembershipId={Guid.NewGuid()};
                EXEC dbo.usp_CreateUserAndMembership @UserId={member}, @Email={"member@example.invalid"},
                    @NormalizedEmail={"MEMBER@EXAMPLE.INVALID"}, @OrganizationId={organization},
                    @MembershipId={Guid.NewGuid()}, @RoleCode={"Member"};
                """);
            db.ExternalIdentities.AddRange(
                new ExternalIdentity { Id = Guid.NewGuid(), UserId = user, Issuer = issuer, Subject = "owner" },
                new ExternalIdentity { Id = Guid.NewGuid(), UserId = member, Issuer = issuer, Subject = "member" });
            await db.SaveChangesAsync();
            using var bitmap = new SKBitmap(32, 16);
            bitmap.Erase(SKColors.CornflowerBlue);
            using var image = SKImage.FromBitmap(bitmap);
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            var bytes = encoded.ToArray();
            var pending = new SqlImagePendingStore(db);
            var blobs = new ImageBlobStore(container);
            var registrations = new ServiceCollection();
            registrations.AddLogging();
            registrations.AddScoped(_ => new IdentityDbContext(options));
            registrations.AddImageStorage(container);
            await using var services = registrations.BuildServiceProvider();
            await using var serviceScope = services.CreateAsyncScope();
            var service = serviceScope.ServiceProvider.GetRequiredService<IImageService>();
            Assert.Equal(ImageReadStatus.Inaccessible, (await service.ReadAsync(issuer, "unknown", null, CancellationToken.None)).Status);
            Assert.Equal(ImageReadStatus.Absent, (await service.ReadAsync(issuer, "owner", null, CancellationToken.None)).Status);
            using (var invalid = new MemoryStream([1, 2, 3]))
                Assert.Equal(ImageMutationStatus.Invalid,
                    (await service.ChangeAsync(issuer, "owner", null, null, invalid, "image-test", CancellationToken.None)).Status);

            await using (var held = await blobs.AcquireAsync(ImageOwnerKind.User, user, CancellationToken.None))
            {
                using var upload = new MemoryStream(bytes);
                Assert.Equal(ImageMutationStatus.Accepted,
                    (await service.ChangeAsync(issuer, "owner", null, null, upload, "image-test", CancellationToken.None)).Status);
                Assert.Equal(ImageReadStatus.Pending, (await service.ReadAsync(issuer, "owner", null, CancellationToken.None)).Status);
            }
            var pendingUser = Assert.Single(await pending.ListAsync(null, 10, CancellationToken.None));
            var publicContainer = new BlobContainerClient(azurite.GetConnectionString(), "publicimages");
            await publicContainer.CreateAsync(PublicAccessType.Blob);
            using (var unsafeRecovery = new ImageRecoveryHostedService(services.GetRequiredService<IServiceScopeFactory>(),
                new ImageBlobStore(publicContainer), publicContainer, NullLoggerFactory.Instance, NullLogger<ImageRecoveryHostedService>.Instance))
                await Assert.ThrowsAsync<InvalidOperationException>(() => unsafeRecovery.StartAsync(CancellationToken.None));
            await db.Database.ExecuteSqlRawAsync("CREATE USER image_no_permissions WITHOUT LOGIN;");
            var restrictedRegistrations = new ServiceCollection();
            var restrictedConnection = new SqlConnectionStringBuilder(connection.ConnectionString) { Pooling = false };
            var restrictedOptions = new DbContextOptionsBuilder<IdentityDbContext>()
                .UseSqlServer(restrictedConnection.ConnectionString).Options;
            restrictedRegistrations.AddScoped(_ =>
            {
                var restricted = new IdentityDbContext(restrictedOptions);
                restricted.Database.OpenConnection();
                restricted.Database.ExecuteSqlRaw("EXECUTE AS USER = 'image_no_permissions';");
                return restricted;
            });
            await using var restrictedServices = restrictedRegistrations.BuildServiceProvider();
            using (var unauthorizedRecovery = new ImageRecoveryHostedService(restrictedServices.GetRequiredService<IServiceScopeFactory>(),
                blobs, container, NullLoggerFactory.Instance, NullLogger<ImageRecoveryHostedService>.Instance))
                await Assert.ThrowsAsync<InvalidOperationException>(() => unauthorizedRecovery.StartAsync(CancellationToken.None));
            var recovery = Assert.Single(services.GetServices<IHostedService>().OfType<ImageRecoveryHostedService>());
            await recovery.StartAsync(CancellationToken.None);
            try
            {
                await foreach (var _ in container.GetBlobsAsync(BlobTraits.None, BlobStates.None, "_health/", CancellationToken.None))
                    Assert.Fail("Startup left an active probe blob.");
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                while (await pending.ReadAsync(pendingUser, timeout.Token) is not null)
                    await Task.Delay(100, timeout.Token);
            }
            finally
            {
                await recovery.StopAsync(CancellationToken.None);
            }
            var photo = await service.ReadAsync(issuer, "owner", null, CancellationToken.None);
            Assert.Equal(ImageReadStatus.Available, photo.Status);
            using (var decoded = SKBitmap.Decode(photo.Content))
            {
                Assert.Equal(32, decoded.Width);
                Assert.Equal(16, decoded.Height);
            }
            var version = await db.Organizations.Where(x => x.Id == organization).Select(x => x.Version).SingleAsync();
            using (var upload = new MemoryStream(bytes))
                Assert.Equal(ImageMutationStatus.Forbidden,
                    (await service.ChangeAsync(issuer, "member", organization, version, upload, "image-test", CancellationToken.None)).Status);
            using (var upload = new MemoryStream(bytes))
                Assert.Equal(ImageMutationStatus.PreconditionFailed,
                    (await service.ChangeAsync(issuer, "owner", organization, version + 1, upload, "image-test", CancellationToken.None)).Status);
            using (var upload = new MemoryStream(bytes))
                Assert.Equal(new ImageMutation(ImageMutationStatus.Accepted, version + 1),
                    await service.ChangeAsync(issuer, "owner", organization, version, upload, "image-test", CancellationToken.None));
            Assert.Equal(ImageReadStatus.Available,
                (await service.ReadAsync(issuer, "member", organization, CancellationToken.None)).Status);
            Assert.Equal(ImageReadStatus.Inaccessible,
                (await service.ReadAsync(issuer, "unknown", organization, CancellationToken.None)).Status);
            Assert.Equal(ImageMutationStatus.Accepted,
                (await service.ChangeAsync(issuer, "owner", null, null, null, "image-test", CancellationToken.None)).Status);
            Assert.Equal(ImageReadStatus.Absent, (await service.ReadAsync(issuer, "owner", null, CancellationToken.None)).Status);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }
}
