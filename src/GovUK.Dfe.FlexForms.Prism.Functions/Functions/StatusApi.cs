using GovUK.Dfe.FlexForms.Prism.Data;
using GovUK.Dfe.FlexForms.Prism.Data.Entities;
using GovUK.Dfe.FlexForms.Prism.Flattener;
using GovUK.Dfe.FlexForms.Prism.Functions.ControlPlane;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using static GovUK.Dfe.FlexForms.Prism.Functions.Functions.AdminResponses;

namespace GovUK.Dfe.FlexForms.Prism.Functions.Functions;

/// <summary>Projection state for one tenant: how much reporting holds and how recent it is.</summary>
/// <param name="Applications">Projected applications, deleted ones excluded.</param>
/// <param name="LatestSourceChangeAt">The newest source change projected (<c>SourceOccurredAt</c>).</param>
/// <param name="OutdatedProjections">Applications projected by an older projector or view contract than this build.</param>
public sealed record PrismTenantStatus(
    Guid TenantId,
    int Applications,
    DateTime? LatestSourceChangeAt,
    DateTime? LatestProjectedAt,
    int OutdatedProjections);

/// <summary>A backfill or reconciliation run.</summary>
public sealed record PrismOperationStatus(
    Guid OperationId,
    OperationKind Kind,
    Guid? TenantId,
    BackfillStatus Status,
    int ApplicationsScanned,
    int MessagesEnqueued,
    DateTime CreatedAt,
    DateTime? CompletedAt,
    string? Error);

/// <summary>What the FlexForms Ledger shows about reporting freshness.</summary>
public sealed record PrismStatusResponse(
    int ProjectorVersion,
    int ContractVersion,
    IReadOnlyList<Guid> ExcludedTenantIds,
    IReadOnlyList<PrismTenantStatus> Tenants,
    IReadOnlyList<PrismOperationStatus> Operations);

/// <summary>
/// Read-only projection status for the FlexForms Ledger (SuperAdmin dashboard). Same caller check as the other
/// control endpoints. It returns counts, dates and run states only: no application data and no personal data.
/// </summary>
public sealed class StatusApi(IAdminAuthenticator authenticator, PrismDbContext db, IOptions<PrismFunctionsOptions> options)
{
    /// <summary>How many finished runs to return after the ones still going.</summary>
    public const int FinishedOperations = 10;

    [Function("GetStatus")]
    public async Task<IActionResult> Get(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "control/status")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var auth = await authenticator.AuthenticateAsync(request, cancellationToken);
        if (Rejected(auth) is { } rejected)
        {
            return rejected;
        }

        return Json(await ReadAsync(cancellationToken), StatusCodes.Status200OK);
    }

    internal async Task<PrismStatusResponse> ReadAsync(CancellationToken cancellationToken)
    {
        var projector = PrismVersions.ProjectorVersion;
        var contract = PrismVersions.ContractVersion;

        var tenants = await db.ApplicationProjectionStates.AsNoTracking()
            .Where(s => s.Lifecycle != ApplicationLifecycle.Deleted)
            .GroupBy(s => s.TenantId)
            .Select(g => new PrismTenantStatus(
                g.Key,
                g.Count(),
                g.Max(s => s.SourceOccurredAt),
                g.Max(s => (DateTime?)s.ProjectedAt),
                g.Count(s => s.ProjectorVersion < projector || s.ContractVersion < contract)))
            .ToListAsync(cancellationToken);

        var running = await db.BackfillOperations.AsNoTracking()
            .Where(o => o.Status == BackfillStatus.Pending || o.Status == BackfillStatus.Running)
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync(cancellationToken);
        var finished = await db.BackfillOperations.AsNoTracking()
            .Where(o => o.Status != BackfillStatus.Pending && o.Status != BackfillStatus.Running)
            .OrderByDescending(o => o.CreatedAt)
            .Take(FinishedOperations)
            .ToListAsync(cancellationToken);

        var operations = running.Concat(finished)
            .Select(o => new PrismOperationStatus(o.OperationId, o.Kind, o.TenantId, o.Status, o.ApplicationsScanned,
                o.MessagesEnqueued, o.CreatedAt, o.CompletedAt, o.Error))
            .ToList();

        return new PrismStatusResponse(projector, contract, options.Value.ExcludedTenantIds,
            tenants.OrderBy(t => t.TenantId).ToList(), operations);
    }
}
