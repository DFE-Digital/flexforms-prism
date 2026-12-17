using GovUK.Dfe.FlexForms.Prism.Flattener;
using GovUK.Dfe.FlexForms.Prism.Functions.Functions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace GovUK.Dfe.FlexForms.Prism.Functions.Tests;

public sealed class HealthApiTests
{
    [Fact]
    public void Get_AnswersOkWithTheBuildAndContractVersions()
    {
        var result = Assert.IsType<OkObjectResult>(HealthApi.Get(new DefaultHttpContext().Request));

        var body = Assert.IsType<HealthResponse>(result.Value);
        Assert.Equal("ok", body.Status);
        Assert.False(string.IsNullOrWhiteSpace(body.Version));
        Assert.DoesNotContain('+', body.Version);
        Assert.Equal(PrismVersions.ProjectorVersion, body.ProjectorVersion);
        Assert.Equal(PrismVersions.ContractVersion, body.ContractVersion);
    }

    [Fact]
    public void Get_IsAnonymousAndOnlyAnswersGet()
    {
        var parameter = typeof(HealthApi).GetMethod(nameof(HealthApi.Get))!.GetParameters()[0];
        var trigger = Assert.Single(parameter.GetCustomAttributes(typeof(Microsoft.Azure.Functions.Worker.HttpTriggerAttribute), false)
            .Cast<Microsoft.Azure.Functions.Worker.HttpTriggerAttribute>());

        Assert.Equal(Microsoft.Azure.Functions.Worker.AuthorizationLevel.Anonymous, trigger.AuthLevel);
        Assert.Equal(["get"], trigger.Methods!);
        Assert.Equal("health", trigger.Route);
    }
}
