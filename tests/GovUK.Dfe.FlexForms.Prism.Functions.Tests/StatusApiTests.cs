using GovUK.Dfe.FlexForms.Prism.Data;
using GovUK.Dfe.FlexForms.Prism.Data.Entities;
using GovUK.Dfe.FlexForms.Prism.Data.Tests;
using GovUK.Dfe.FlexForms.Prism.Flattener;
using GovUK.Dfe.FlexForms.Prism.Functions.ControlPlane;
using GovUK.Dfe.FlexForms.Prism.Functions.Functions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Azure.Functions.Worker;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace GovUK.Dfe.FlexForms.Prism.Functions.Tests;

/// <summary>The read-only status the FlexForms Ledger uses for reporting freshness.</summary>
public sealed class StatusApiTests
{
    private static readonly IOptions<PrismFunctionsOptions> Options = Microsoft.Extensions.Options.Options.Create(new PrismFunctionsOptions());

    private static IAdminAuthenticator Caller(AdminAuthStatus status)
    {
        var authenticator = Substitute.For<IAdminAuthenticator>();
        authenticator.AuthenticateAsync(Arg.Any<HttpRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AdminAuthResult(status, status == AdminAuthStatus.Authorized ? "ledger (1)" : null));
        return authenticator;
    }

    [Theory]
    [InlineData(AdminAuthStatus.Unauthenticated, 401)]
    [InlineData(AdminAuthStatus.Forbidden, 403)]
    public async Task Callers_without_admin_rights_are_rejected_before_any_read(AdminAuthStatus status, int expected)
    {
        // A context that is never connected: rejection must not touch the database.
        await using var db = new PrismDbContext(new DbContextOptionsBuilder<PrismDbContext>()
            .UseSqlServer("Server=unused;Database=unused;Connect Timeout=1").Options);

        var result = (IStatusCodeActionResult)await new StatusApi(Caller(status), db, Options).Get(new DefaultHttpContext().Request, default);

        Assert.Equal(expected, result.StatusCode);
    }

    [Fact]
    public void Is_a_get_at_control_status_with_the_control_plane_check()
    {
        var method = typeof(StatusApi).GetMethod(nameof(StatusApi.Get))!;
        var trigger = (HttpTriggerAttribute)method.GetParameters()[0].GetCustomAttributes(typeof(HttpTriggerAttribute), false).Single();

        Assert.Equal("control/status", trigger.Route);
        Assert.Equal(["get"], trigger.Methods!);
    }
}

/// <summary>Counts and dates read from a real database.</summary>
[Collection(SqlServerCollection.Name)]
public sealed class StatusApiDatabaseTests(SqlServerFixture sql)
{
    [Fact]
    public async Task Counts_live_applications_per_tenant_and_flags_outdated_projections()
    {
        var tenant = Guid.NewGuid();
        var newest = new DateTime(2026, 12, 17, 9, 0, 0, DateTimeKind.Utc);
        await using (var seed = sql.CreateContext())
        {
            seed.ApplicationProjectionStates.AddRange(
                State(tenant, ApplicationLifecycle.Submitted, newest, PrismVersions.ProjectorVersion),
                State(tenant, ApplicationLifecycle.Draft, newest.AddHours(-2), PrismVersions.ProjectorVersion - 1),
                State(tenant, ApplicationLifecycle.Deleted, newest.AddHours(1), PrismVersions.ProjectorVersion));
            await seed.SaveChangesAsync();
        }

        await using var db = sql.CreateContext();
        var api = new StatusApi(Substitute.For<IAdminAuthenticator>(), db,
            Microsoft.Extensions.Options.Options.Create(new PrismFunctionsOptions { ExcludedTenantIds = [Guid.Empty] }));

        var status = await api.ReadAsync(default);

        var row = Assert.Single(status.Tenants, t => t.TenantId == tenant);
        Assert.Equal((2, newest, 1), (row.Applications, row.LatestSourceChangeAt, row.OutdatedProjections));
        Assert.Equal(PrismVersions.ProjectorVersion, status.ProjectorVersion);
        Assert.Equal([Guid.Empty], status.ExcludedTenantIds);
    }

    private static ApplicationProjectionState State(Guid tenant, ApplicationLifecycle lifecycle, DateTime occurred, int projector) => new()
    {
        TenantId = tenant,
        ApplicationId = Guid.NewGuid(),
        Lifecycle = lifecycle,
        SourceRevision = 1,
        SourceOccurredAt = occurred,
        ProjectorVersion = projector,
        ContractVersion = PrismVersions.ContractVersion,
        CreatedAt = occurred,
        ProjectedAt = occurred,
    };
}
