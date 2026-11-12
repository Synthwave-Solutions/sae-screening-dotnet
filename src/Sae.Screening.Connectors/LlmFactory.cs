using Anthropic.Foundry;
using Azure;
using Azure.AI.OpenAI;
using Azure.Identity;
using Microsoft.Extensions.AI;
using Sae.Screening.Core.Config;
using Sae.Screening.Core.Llm;

namespace Sae.Screening.Connectors;

/// <summary>
/// The model provider (ADR-45). Claude through Microsoft Foundry in Solar Africa's tenant (a region that offers it:
/// US or Sweden Central), or an Azure OpenAI deployment as the fallback. Managed identity in Azure; an API key
/// only for local runs. Without a provider every agent still runs on its deterministic rules.
/// </summary>
public static class LlmFactory
{
    public const string CognitiveScope = "https://cognitiveservices.azure.com/.default";

    public static ILlm Create(ScreeningOptions options, ISecrets secrets)
    {
        var client = CreateChatClient(options, secrets);
        return client is null ? new NoLlm() : new ChatClientLlm(client);
    }

    public static IChatClient? CreateChatClient(ScreeningOptions options, ISecrets secrets)
    {
        switch (options.LlmProvider)
        {
            case "foundry_claude" when !string.IsNullOrEmpty(options.FoundryResource):
                {
                    var key = secrets.TryGet("foundry-api-key");
                    IAnthropicFoundryCredentials credentials = !string.IsNullOrEmpty(key)
                        ? new AnthropicFoundryApiKeyCredentials(key, options.FoundryResource)
                        : new AnthropicFoundryIdentityTokenCredentials(new DefaultAzureCredential(), options.FoundryResource, [CognitiveScope]);
                    return new AnthropicFoundryClient(credentials).AsIChatClient(options.FoundryModel);
                }
            case "azure_openai" when !string.IsNullOrEmpty(options.AzureOpenAiEndpoint) && !string.IsNullOrEmpty(options.AzureOpenAiDeployment):
                {
                    var key = secrets.TryGet("azure-openai-api-key");
                    var endpoint = new Uri(options.AzureOpenAiEndpoint);
                    var azure = !string.IsNullOrEmpty(key)
                        ? new AzureOpenAIClient(endpoint, new AzureKeyCredential(key))
                        : new AzureOpenAIClient(endpoint, new DefaultAzureCredential());
                    return azure.GetChatClient(options.AzureOpenAiDeployment).AsIChatClient();
                }
            default:
                return null;
        }
    }
}
