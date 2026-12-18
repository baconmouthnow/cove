using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Cove.Api.Services;
using Cove.Core.DTOs;
using Cove.Core.Interfaces;
using Cove.Tests.Postgres;
using Microsoft.Extensions.DependencyInjection;

namespace Cove.Tests.Integration;

/// <summary>
/// Guards how Program registers the metadata-server client. Nothing at compile time ties the registration
/// to what the client needs, so these resolve it from the real host.
/// </summary>
[RequiresPostgres]
public sealed class MetadataServerRegistrationSmokeTests
{
    /// <summary>
    /// Extensions can bind only Cove.Core types, so they resolve <see cref="IMetadataServerService"/> rather
    /// than the concrete <c>Cove.Api</c> client. Dropping that registration would silently return null to every
    /// extension that resolves it.
    /// </summary>
    [Fact]
    public void IMetadataServerService_ResolvesToTheHostMetadataServerClient()
    {
        using var factory = new CoveWebApplicationFactory();
        using var scope = factory.Services.CreateScope();

        var service = scope.ServiceProvider.GetService<IMetadataServerService>();

        Assert.IsType<MetadataServerService>(service);
    }

    /// <summary>
    /// Metadata servers behind Cloudflare, such as JAVStash, answer a request without a User-Agent with a 403
    /// HTML page instead of GraphQL.
    /// </summary>
    [Fact]
    public async Task MetadataServerClient_SendsACoveUserAgent()
    {
        var userAgents = new ConcurrentQueue<string>();
        using var factory = new CoveWebApplicationFactory(configureTestServices: services =>
            services.AddHttpClient<MetadataServerService>()
                .ConfigurePrimaryHttpMessageHandler(() => new RecordingMetadataServerHandler(userAgents)));
        using var scope = factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<MetadataServerService>();

        var result = await service.ValidateAsync(
            new MetadataServerDto { Endpoint = "https://stash-box.invalid/graphql", ApiKey = "test-key" },
            TestContext.Current.CancellationToken);

        Assert.True(result.Valid, result.Status);
        Assert.StartsWith("Cove/", Assert.Single(userAgents));
    }

    private sealed class RecordingMetadataServerHandler(ConcurrentQueue<string> userAgents) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            userAgents.Enqueue(request.Headers.UserAgent.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"data":{"me":{"name":"tester"}}}""", Encoding.UTF8, "application/json"),
            });
        }
    }
}
