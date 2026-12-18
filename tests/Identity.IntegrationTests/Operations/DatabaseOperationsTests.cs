using System.Data;
using Identity.Domain;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.Operations;

/// <summary>Integration tests for membership and ownership database procedures.</summary>
/// <param name="fixture">The shared database fixture used by the tests.</param>
[Collection(DatabaseCollection.Name)]
public sealed class DatabaseOperationsTests(DatabaseFixture fixture)
{
    private static readonly int[] DuplicateKeyErrorNumbers = [2601, 2627];
    private static readonly int[] PermissionErrorNumbers = [229, 1088];

    /// <summary>Allows the restricted API role to restore only the matching archived organization version.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RestrictedRuntimeCanRestoreArchivedOrganization()
    {
        var owner = Guid.NewGuid();
        var organization = Guid.NewGuid();
        await using var connection = await OpenRuntimeConnectionAsync();
        await CreateOwnerAsync(connection, owner, organization, Guid.NewGuid());
        await ExecuteProcedureAsync(connection, "usp_UpdateOrganization",
            ("@OrganizationId", organization), ("@ExpectedVersion", 0L), ("@Name", DBNull.Value), ("@Archive", true));
        var wrongOwner = await Assert.ThrowsAsync<SqlException>(() => ExecuteProcedureAsync(connection, "usp_RestoreOrganization",
            ("@OrganizationId", organization), ("@OwnerUserId", Guid.NewGuid()), ("@ExpectedVersion", 1L)));
        Assert.Equal(51002, wrongOwner.Number);
        var stale = await Assert.ThrowsAsync<SqlException>(() => ExecuteProcedureAsync(connection, "usp_RestoreOrganization",
            ("@OrganizationId", organization), ("@OwnerUserId", owner), ("@ExpectedVersion", 0L)));
        Assert.Equal(51002, stale.Number);
        await ExecuteProcedureAsync(connection, "usp_RestoreOrganization",
            ("@OrganizationId", organization), ("@OwnerUserId", owner), ("@ExpectedVersion", 1L));
        await using var context = fixture.CreateContext();
        var restored = await context.Set<Organization>().AsNoTracking().SingleAsync(x => x.Id == organization);
        Assert.Equal("active", restored.Status);
        Assert.Equal(2, restored.Version);
    }

    /// <summary>Creates, changes, transfers, and removes memberships through atomic runtime operations.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RuntimeOperationsCreateChangeTransferAndRemoveAtomically()
    {
        var owner = Guid.NewGuid();
        var target = Guid.NewGuid();
        var organization = Guid.NewGuid();
        var secondOrganization = Guid.NewGuid();
        var ownerMembership = Guid.NewGuid();
        var targetMembership = Guid.NewGuid();
        var targetSecondMembership = Guid.NewGuid();
        await using var connection = await OpenRuntimeConnectionAsync();
        await CreateOwnerAsync(connection, owner, organization, ownerMembership);
        await ExecuteProcedureAsync(connection, "usp_CreateOrganization",
            ("@UserId", owner), ("@OrganizationId", secondOrganization), ("@OrganizationName", "Second"), ("@MembershipId", Guid.NewGuid()));
        await CreateMemberAsync(connection, target, organization, targetMembership);
        await ExecuteProcedureAsync(connection, "usp_AddMembership",
            ("@UserId", target), ("@OrganizationId", secondOrganization), ("@MembershipId", targetSecondMembership), ("@RoleCode", RoleCodes.Member));
        await ExecuteProcedureAsync(connection, "usp_ChangeMembershipRole",
            ("@OrganizationId", organization), ("@MembershipId", targetMembership), ("@ExpectedVersion", 0L), ("@RoleCode", RoleCodes.Admin));
        await ExecuteProcedureAsync(connection, "usp_TransferOwnership",
            ("@OrganizationId", organization), ("@CurrentOwnerUserId", owner), ("@TargetUserId", target), ("@ExpectedVersion", 0L));

        await using (var context = fixture.CreateContext())
        {
            var persistedOrganization = await context.Set<Organization>().AsNoTracking().SingleAsync(x => x.Id == organization);
            var memberships = await context.Set<Membership>().AsNoTracking().Where(x => x.OrganizationId == organization).ToListAsync();
            Assert.Equal(target, persistedOrganization.OwnerUserId);
            Assert.Equal(1, persistedOrganization.Version);
            Assert.Contains(memberships, x => x.UserId == owner && x.RoleCode == RoleCodes.Admin && x.IsActive && x.Version == 1);
            Assert.Contains(memberships, x => x.UserId == target && x.RoleCode == RoleCodes.Owner && x.IsActive && x.Version == 2);
        }

        await ExecuteProcedureAsync(connection, "usp_RemoveMembership",
            ("@OrganizationId", organization), ("@MembershipId", ownerMembership), ("@ExpectedVersion", 1L));
        await ExecuteProcedureAsync(connection, "usp_RemoveMembership",
            ("@OrganizationId", secondOrganization), ("@MembershipId", targetSecondMembership), ("@ExpectedVersion", 0L));
        var error = await Assert.ThrowsAsync<SqlException>(() => ExecuteProcedureAsync(connection, "usp_RemoveMembership",
            ("@OrganizationId", organization), ("@MembershipId", targetMembership), ("@ExpectedVersion", 2L)));
        Assert.Equal(51003, error.Number);
    }

    /// <summary>Rejects protected or stale mutations without changing persisted ownership or roles.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ProtectedOrStaleMutationsFailWithoutChangingState()
    {
        var owner = Guid.NewGuid();
        var target = Guid.NewGuid();
        var organization = Guid.NewGuid();
        var ownerMembership = Guid.NewGuid();
        var targetMembership = Guid.NewGuid();
        await using var connection = await OpenRuntimeConnectionAsync();
        await CreateOwnerAsync(connection, owner, organization, ownerMembership);
        await CreateMemberAsync(connection, target, organization, targetMembership);

        var ownerChange = await Assert.ThrowsAsync<SqlException>(() => ExecuteProcedureAsync(connection, "usp_ChangeMembershipRole",
            ("@OrganizationId", organization), ("@MembershipId", ownerMembership), ("@ExpectedVersion", 0L), ("@RoleCode", RoleCodes.Member)));
        Assert.Equal(51002, ownerChange.Number);
        foreach (var role in new[] { "Owner", "Owner ", "owner" })
        {
            var reserved = await Assert.ThrowsAsync<SqlException>(() => ExecuteProcedureAsync(connection, "usp_ChangeMembershipRole",
                ("@OrganizationId", organization), ("@MembershipId", targetMembership), ("@ExpectedVersion", 0L), ("@RoleCode", role)));
            Assert.Equal(51001, reserved.Number);
        }

        var stale = await Assert.ThrowsAsync<SqlException>(() => ExecuteProcedureAsync(connection, "usp_TransferOwnership",
            ("@OrganizationId", organization), ("@CurrentOwnerUserId", owner), ("@TargetUserId", target), ("@ExpectedVersion", 1L)));
        Assert.Equal(51005, stale.Number);
        await using var context = fixture.CreateContext();
        Assert.Equal(owner, (await context.Set<Organization>().AsNoTracking().SingleAsync(x => x.Id == organization)).OwnerUserId);
        Assert.Equal(RoleCodes.Owner, (await context.Set<Membership>().AsNoTracking().SingleAsync(x => x.Id == ownerMembership)).RoleCode);
        Assert.Equal(RoleCodes.Member, (await context.Set<Membership>().AsNoTracking().SingleAsync(x => x.Id == targetMembership)).RoleCode);
    }

    /// <summary>Rolls back failed creation, including user rows and the caller's ambient transaction.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task FailedCreationRollsBackUserAndAmbientTransaction()
    {
        var owner = Guid.NewGuid();
        var organization = Guid.NewGuid();
        var membership = Guid.NewGuid();
        var abandonedOwner = Guid.NewGuid();
        var attemptedUser = Guid.NewGuid();
        await using var connection = await OpenRuntimeConnectionAsync();
        await CreateOwnerAsync(connection, owner, organization, membership);
        await ExecuteTextAsync(connection, "BEGIN TRANSACTION");
        await CreateOwnerAsync(connection, abandonedOwner, Guid.NewGuid(), Guid.NewGuid());
        var error = await Assert.ThrowsAsync<SqlException>(() => CreateMemberAsync(connection, attemptedUser, organization, membership));
        Assert.Contains(error.Number, DuplicateKeyErrorNumbers);
        await using var context = fixture.CreateContext();
        Assert.False(await context.Set<User>().AnyAsync(x => x.Id == attemptedUser || x.Id == abandonedOwner));
        Assert.True(await context.Set<User>().AnyAsync(x => x.Id == owner));
    }

    /// <summary>Enlists a successful procedure in the caller's transaction so its changes can be rolled back.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task SuccessfulProcedureParticipatesInCallerRollback()
    {
        var owner = Guid.NewGuid();
        await using var connection = await OpenRuntimeConnectionAsync();
        await ExecuteTextAsync(connection, "BEGIN TRANSACTION");
        await CreateOwnerAsync(connection, owner, Guid.NewGuid(), Guid.NewGuid());
        await ExecuteTextAsync(connection, "ROLLBACK TRANSACTION");
        await using var context = fixture.CreateContext();
        Assert.False(await context.Set<User>().AnyAsync(x => x.Id == owner));
    }

    /// <summary>Rejects snapshot-isolation transactions before creating a user or organization.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task SnapshotTransactionIsRejectedBeforeMutation()
    {
        var owner = Guid.NewGuid();
        await using var connection = await OpenRuntimeConnectionAsync();
        await ExecuteTextAsync(connection, "SET TRANSACTION ISOLATION LEVEL SNAPSHOT; BEGIN TRANSACTION; SELECT COUNT_BIG(*) FROM dbo.Users;");
        var error = await Assert.ThrowsAsync<SqlException>(() => CreateOwnerAsync(connection, owner, Guid.NewGuid(), Guid.NewGuid()));
        Assert.Equal(51007, error.Number);
        await using var context = fixture.CreateContext();
        Assert.False(await context.Set<User>().AnyAsync(x => x.Id == owner));
    }

    /// <summary>Denies direct data and schema mutations against core tables for the runtime role.</summary>
    /// <param name="table">The protected core table to attempt to mutate or alter.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData("Users")]
    [InlineData("Organizations")]
    [InlineData("Memberships")]
    [InlineData("Roles")]
    [InlineData("Permissions")]
    public async Task RuntimeCannotMutateOrAlterCoreTablesDirectly(string table)
    {
        await using var connection = await OpenRuntimeConnectionAsync();
        foreach (var sql in new[]
        {
            $"DELETE FROM dbo.[{table}] WHERE 1 = 0",
            $"UPDATE dbo.[{table}] SET Id = Id WHERE 1 = 0",
            $"INSERT INTO dbo.[{table}] DEFAULT VALUES",
            $"TRUNCATE TABLE dbo.[{table}]",
            $"ALTER TABLE dbo.[{table}] ADD UnauthorizedColumn int NULL"
        })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => ExecuteTextAsync(connection, sql));
            Assert.Contains(error.Number, PermissionErrorNumbers);
        }
    }

    /// <summary>Denies direct data and schema mutations against role grants for the runtime role.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RuntimeCannotMutateOrAlterRoleGrantsDirectly()
    {
        await using var connection = await OpenRuntimeConnectionAsync();
        foreach (var sql in new[]
        {
            "DELETE FROM dbo.RolePermissions WHERE 1 = 0",
            "UPDATE dbo.RolePermissions SET RoleId = RoleId WHERE 1 = 0",
            "INSERT INTO dbo.RolePermissions DEFAULT VALUES",
            "TRUNCATE TABLE dbo.RolePermissions",
            "ALTER TABLE dbo.RolePermissions ADD UnauthorizedColumn int NULL"
        })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => ExecuteTextAsync(connection, sql));
            Assert.Contains(error.Number, PermissionErrorNumbers);
        }
    }

    /// <summary>Denies the runtime role access to internal database helper procedures.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RuntimeCannotExecuteInternalHelpers()
    {
        await using var connection = await OpenRuntimeConnectionAsync();
        var error = await Assert.ThrowsAsync<SqlException>(() => ExecuteProcedureAsync(connection, "usp_LockCore"));
        Assert.Equal(229, error.Number);
    }

    /// <summary>Serializes concurrent removal of a user's memberships without deleting the user.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ConcurrentRemovalsCanLeaveAUserWithoutMembership()
    {
        var owner = Guid.NewGuid();
        var user = Guid.NewGuid();
        var firstOrganization = Guid.NewGuid();
        var secondOrganization = Guid.NewGuid();
        var firstMembership = Guid.NewGuid();
        var secondMembership = Guid.NewGuid();
        await using var connection = await OpenRuntimeConnectionAsync();
        await CreateOwnerAsync(connection, owner, firstOrganization, Guid.NewGuid());
        await ExecuteProcedureAsync(connection, "usp_CreateOrganization",
            ("@UserId", owner), ("@OrganizationId", secondOrganization), ("@OrganizationName", "Second"), ("@MembershipId", Guid.NewGuid()));
        await CreateMemberAsync(connection, user, firstOrganization, firstMembership);
        await ExecuteProcedureAsync(connection, "usp_AddMembership",
            ("@UserId", user), ("@OrganizationId", secondOrganization), ("@MembershipId", secondMembership), ("@RoleCode", RoleCodes.Member));

        async Task RemoveAsync(Guid organizationId, Guid membershipId)
        {
            await using var runtime = await OpenRuntimeConnectionAsync();
            await ExecuteProcedureAsync(runtime, "usp_RemoveMembership",
                ("@OrganizationId", organizationId), ("@MembershipId", membershipId), ("@ExpectedVersion", 0L));
        }

        await Task.WhenAll(RemoveAsync(firstOrganization, firstMembership), RemoveAsync(secondOrganization, secondMembership));
        await using var context = fixture.CreateContext();
        Assert.False(await context.Set<Membership>().AnyAsync(x => x.UserId == user));
        Assert.True(await context.Set<User>().AnyAsync(x => x.Id == user));
    }

    /// <summary>Opens a non-pooled connection and executes as the restricted runtime test user.</summary>
    /// <returns>An open connection running under the runtime test principal.</returns>
    private async Task<SqlConnection> OpenRuntimeConnectionAsync()
    {
        var connectionString = new SqlConnectionStringBuilder(fixture.ConnectionString) { Pooling = false };
        var connection = new SqlConnection(connectionString.ConnectionString);
        await connection.OpenAsync();
        await ExecuteTextAsync(connection, "EXECUTE AS USER = 'identity_foundation_test'");
        return connection;
    }

    /// <summary>Creates an owner, organization, and owner membership through the core database procedure.</summary>
    /// <param name="connection">The open runtime database connection.</param>
    /// <param name="userId">The owner user identifier.</param>
    /// <param name="organizationId">The organization identifier to create.</param>
    /// <param name="membershipId">The owner's membership identifier.</param>
    /// <returns>A task that completes when the procedure finishes.</returns>
    private static Task CreateOwnerAsync(SqlConnection connection, Guid userId, Guid organizationId, Guid membershipId)
        => ExecuteProcedureAsync(connection, "usp_CreateUserAndOrganization",
            ("@UserId", userId), ("@Email", $"{userId:N}@example.invalid"),
            ("@NormalizedEmail", $"{userId:N}@example.invalid".ToUpperInvariant()), ("@OrganizationId", organizationId),
            ("@OrganizationName", "Example"), ("@MembershipId", membershipId));

    /// <summary>Creates a member user and membership through the core database procedure.</summary>
    /// <param name="connection">The open runtime database connection.</param>
    /// <param name="userId">The member user identifier.</param>
    /// <param name="organizationId">The organization identifier for the membership.</param>
    /// <param name="membershipId">The membership identifier to create.</param>
    /// <returns>A task that completes when the procedure finishes.</returns>
    private static Task CreateMemberAsync(SqlConnection connection, Guid userId, Guid organizationId, Guid membershipId)
        => ExecuteProcedureAsync(connection, "usp_CreateUserAndMembership",
            ("@UserId", userId), ("@Email", $"{userId:N}@example.invalid"),
            ("@NormalizedEmail", $"{userId:N}@example.invalid".ToUpperInvariant()), ("@OrganizationId", organizationId),
            ("@MembershipId", membershipId), ("@RoleCode", RoleCodes.Member));

    /// <summary>Executes a stored procedure with the supplied named parameter values.</summary>
    /// <param name="connection">The open connection on which to execute the procedure.</param>
    /// <param name="procedure">The procedure name without its schema prefix.</param>
    /// <param name="parameters">The procedure parameters and their values.</param>
    /// <returns>A task that completes when the procedure execution finishes.</returns>
    private static async Task ExecuteProcedureAsync(SqlConnection connection, string procedure, params (string Name, object Value)[] parameters)
    {
        await using var command = new SqlCommand($"dbo.{procedure}", connection) { CommandType = CommandType.StoredProcedure };
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Executes a SQL statement on the supplied open connection.</summary>
    /// <param name="connection">The open database connection.</param>
    /// <param name="sql">The SQL statement to execute.</param>
    /// <returns>A task that completes when the statement execution finishes.</returns>
    private static async Task ExecuteTextAsync(SqlConnection connection, string sql)
    {
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
