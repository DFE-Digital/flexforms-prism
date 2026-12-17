using System.Reflection;
using GovUK.Dfe.FlexForms.Prism.Flattener;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace GovUK.Dfe.FlexForms.Prism.Functions.Functions;

/// <summary>Body of <c>GET /api/health</c>.</summary>
public sealed record HealthResponse(string Status, string? Version, int ProjectorVersion, int ContractVersion);

/// <summary>
/// Liveness check for monitoring, such as the FlexForms Ledger's Prism tile (<c>Prism:ControlApi:BaseUrl</c> +
/// <c>api/health</c>). Anonymous and cheap on purpose: it says the Function App is up and which build, projector and
/// view contract it runs. It reads no data and calls no dependency (SQL, Service Bus, the FlexForms API), so a
/// dependency blip never fails the probe, and it returns nothing about tenants or configuration.
/// </summary>
public static class HealthApi
{
    private static readonly string? Version =
        typeof(HealthApi).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0];

    [Function("Health")]
    public static IActionResult Get(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "health")] HttpRequest request) =>
        new OkObjectResult(Current());

    public static HealthResponse Current() =>
        new("ok", Version, PrismVersions.ProjectorVersion, PrismVersions.ContractVersion);
}
