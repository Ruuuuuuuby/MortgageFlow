using System.Text.Json;

namespace MortgageFlow.ApiGateway.Tests;

public sealed class GatewayRouteContractTests
{
    private static JsonDocument Configuration => JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "appsettings.json")));

    [Theory]
    [InlineData("loans-root", "/api/loans", "loan")]
    [InlineData("loans", "/api/loans/{**catch-all}", "loan")]
    [InlineData("outbox-root", "/api/outbox", "loan")]
    [InlineData("outbox", "/api/outbox/{**catch-all}", "loan")]
    [InlineData("validation", "/api/validation/{**catch-all}", "validation")]
    [InlineData("simulator", "/api/simulator/{**catch-all}", "validation")]
    [InlineData("integrations", "/api/integrations/{**catch-all}", "integration")]
    public void Collection_and_nested_route_contracts_map_to_expected_clusters(string routeName, string path, string cluster)
    {
        using var json = Configuration;
        var route = json.RootElement.GetProperty("ReverseProxy").GetProperty("Routes").GetProperty(routeName);
        Assert.Equal(path, route.GetProperty("Match").GetProperty("Path").GetString());
        Assert.Equal(cluster, route.GetProperty("ClusterId").GetString());
    }

    [Fact]
    public void No_mock_encompass_cluster_or_administration_route_is_exposed()
    {
        using var json = Configuration;
        var root = json.RootElement.GetProperty("ReverseProxy");
        Assert.DoesNotContain(root.GetProperty("Clusters").EnumerateObject(), x => x.Name.Contains("mock", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(root.GetProperty("Routes").EnumerateObject(), x => x.Name.Contains("fault", StringComparison.OrdinalIgnoreCase) || x.Name.Contains("oauth", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Internal_clusters_use_docker_dns_and_keep_service_ownership()
    {
        using var json = Configuration;
        var clusters = json.RootElement.GetProperty("ReverseProxy").GetProperty("Clusters");
        Assert.Equal("http://loan-service:8080/", Address(clusters, "loan"));
        Assert.Equal("http://validation-service:8080/", Address(clusters, "validation"));
        Assert.Equal("http://integration-service:8080/", Address(clusters, "integration"));
    }

    private static string? Address(JsonElement clusters, string cluster) => clusters.GetProperty(cluster).GetProperty("Destinations").GetProperty("primary").GetProperty("Address").GetString();
}


public sealed class CorrelationIdMiddlewareTests
{
    [Fact]
    public async Task Valid_correlation_id_is_forwarded_and_returned_with_status()
    {
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        context.Request.Method = "POST";
        context.Request.Path = "/api/loans";
        context.Request.Headers["X-Correlation-ID"] = "11111111-2222-4333-8444-555555555555";
        string? forwarded = null;
        var middleware = new MortgageFlow.ApiGateway.CorrelationIdMiddleware(c =>
        {
            forwarded = c.Request.Headers["X-Correlation-ID"].ToString();
            c.Response.StatusCode = 202;
            return Task.CompletedTask;
        }, Microsoft.Extensions.Logging.Abstractions.NullLogger<MortgageFlow.ApiGateway.CorrelationIdMiddleware>.Instance);
        await middleware.InvokeAsync(context);
        await context.Response.StartAsync();
        Assert.Equal("11111111-2222-4333-8444-555555555555", forwarded);
        Assert.Equal(forwarded, context.Response.Headers["X-Correlation-ID"].ToString());
        Assert.Equal(202, context.Response.StatusCode);
    }

    [Fact]
    public async Task Invalid_correlation_id_is_replaced_with_a_guid()
    {
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        context.Request.Headers["X-Correlation-ID"] = "not-a-guid";
        var middleware = new MortgageFlow.ApiGateway.CorrelationIdMiddleware(_ => Task.CompletedTask, Microsoft.Extensions.Logging.Abstractions.NullLogger<MortgageFlow.ApiGateway.CorrelationIdMiddleware>.Instance);
        await middleware.InvokeAsync(context);
        await context.Response.StartAsync();
        Assert.True(Guid.TryParse(context.Request.Headers["X-Correlation-ID"], out _));
        Assert.Equal(context.Request.Headers["X-Correlation-ID"].ToString(), context.Response.Headers["X-Correlation-ID"].ToString());
    }
}
