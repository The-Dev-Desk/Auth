using Auth.Application.Features.Organizations.TransferOwnership;
using Auth.Domain.Organizations;
using Xunit;

namespace Auth.UnitTests.Architecture;

/// <summary>Verifies dependency boundaries of the domain and application assemblies.</summary>
public sealed class ArchitectureDependencyTests
{
    /// <summary>Checks the domain assembly does not reference outer layers or persistence frameworks.</summary>
    [Fact]
    public void DomainDoesNotDependOnOuterLayersOrPersistenceFrameworks()
    {
        var references = typeof(Organization).Assembly.GetReferencedAssemblies().Select(reference => reference.Name).ToArray();

        Assert.DoesNotContain(references, IsOuterLayerOrFramework);
        Assert.DoesNotContain("Auth.Application", references);
        Assert.DoesNotContain(references, reference => reference is not null && reference.StartsWith("MediatR", StringComparison.Ordinal));
    }

    /// <summary>Checks the application depends on the domain but not outer layers or persistence frameworks.</summary>
    [Fact]
    public void ApplicationDoesNotDependOnOuterLayersOrPersistenceFrameworks()
    {
        var references = typeof(OwnershipTransferService).Assembly.GetReferencedAssemblies().Select(reference => reference.Name).ToArray();

        Assert.Contains("Auth.Domain", references);
        Assert.DoesNotContain(references, IsOuterLayerOrFramework);
        Assert.DoesNotContain(references, reference => reference is not null && reference.StartsWith("MediatR", StringComparison.Ordinal));
    }

    private static bool IsOuterLayerOrFramework(string? reference) => reference is not null &&
        (reference.StartsWith("Auth.Infrastructure", StringComparison.Ordinal) ||
         reference.StartsWith("Auth.Api", StringComparison.Ordinal) ||
         reference.StartsWith("Auth.Auth0", StringComparison.Ordinal) ||
         reference.StartsWith("Auth.Worker", StringComparison.Ordinal) ||
         reference.StartsWith("Auth.Contracts", StringComparison.Ordinal) ||
         reference.StartsWith("Auth.ServiceDefaults", StringComparison.Ordinal) ||
         reference.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ||
         reference.StartsWith("Microsoft.Data.SqlClient", StringComparison.Ordinal) ||
         reference.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
}
