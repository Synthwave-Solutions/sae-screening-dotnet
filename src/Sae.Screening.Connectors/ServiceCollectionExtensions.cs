using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Sae.Screening.Core.Config;
using Sae.Screening.Core.Llm;
using Sae.Screening.Core.Ports;

namespace Sae.Screening.Connectors;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the options (section "Screening"), secrets, one HttpClient per connector, every client, the
    /// Connectors bundle the workflow uses, and the model.
    /// </summary>
    public static IServiceCollection AddScreeningConnectors(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ScreeningOptions>(configuration.GetSection(ScreeningOptions.Section));
        services.AddSingleton(sp => sp.GetRequiredService<IOptions<ScreeningOptions>>().Value);
        services.AddSingleton<ISecrets>(sp => new KeyVaultSecrets(sp.GetRequiredService<ScreeningOptions>()));

        services.AddHttpClient("monday", c => c.Timeout = TimeSpan.FromSeconds(60));
        services.AddHttpClient("graph", c => c.Timeout = TimeSpan.FromSeconds(120));
        services.AddHttpClient("slack", c => c.Timeout = TimeSpan.FromSeconds(60));
        services.AddHttpClient("searchworks", c => c.Timeout = TimeSpan.FromSeconds(120));
        services.AddHttpClient("tavily", c => c.Timeout = TimeSpan.FromSeconds(90));

        services.AddSingleton<IMondayTokenStore>(sp =>
        {
            var o = sp.GetRequiredService<ScreeningOptions>();
            if (o.CheckpointStore == "cosmos" && !string.IsNullOrEmpty(o.CosmosEndpoint))
            {
                var cosmos = new CosmosClient(o.CosmosEndpoint, new Azure.Identity.DefaultAzureCredential());
                return new CosmosMondayTokenStore(cosmos.GetContainer(o.CosmosDatabase, "oauth-tokens"));
            }
            return new FileMondayTokenStore(Environment.GetEnvironmentVariable("MONDAY_TOKEN_FILE") ?? ".monday-token.json");
        });
        services.AddSingleton(sp => new MondayOAuth(Http(sp, "monday"), sp.GetRequiredService<ScreeningOptions>(),
            sp.GetRequiredService<ISecrets>(), sp.GetRequiredService<IMondayTokenStore>()));
        services.AddSingleton<IMonday>(sp => new MondayClient(Http(sp, "monday"), sp.GetRequiredService<ScreeningOptions>(),
            sp.GetRequiredService<MondayOAuth>()));
        services.AddSingleton<ISharePoint>(sp => new SharePointClient(Http(sp, "graph"), sp.GetRequiredService<ScreeningOptions>(),
            sp.GetRequiredService<ISecrets>()));
        services.AddSingleton<ISlack>(sp => new SlackClient(Http(sp, "slack"), sp.GetRequiredService<ScreeningOptions>(),
            sp.GetRequiredService<ISecrets>()));
        services.AddSingleton<ISearchWorks>(sp => new SearchWorksClient(Http(sp, "searchworks"), sp.GetRequiredService<ScreeningOptions>(),
            sp.GetRequiredService<ISecrets>()));
        services.AddSingleton<IWebResearch>(sp => new TavilyClient(Http(sp, "tavily"), sp.GetRequiredService<ISecrets>()));
        services.AddSingleton(sp => new Sae.Screening.Core.Ports.Connectors(sp.GetRequiredService<IMonday>(), sp.GetRequiredService<ISharePoint>(),
            sp.GetRequiredService<ISlack>(), sp.GetRequiredService<ISearchWorks>(), sp.GetRequiredService<IWebResearch>()));
        services.AddSingleton<ILlm>(sp => LlmFactory.Create(sp.GetRequiredService<ScreeningOptions>(), sp.GetRequiredService<ISecrets>()));
        return services;
    }

    private static HttpClient Http(IServiceProvider sp, string name) => sp.GetRequiredService<IHttpClientFactory>().CreateClient(name);
}
