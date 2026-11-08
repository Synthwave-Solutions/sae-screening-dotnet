"""Claude through Azure AI Foundry, inside the client tenant.

Managed identity in Azure (azure_ad_token_provider); an API key only for local runs.
The model is configuration: the technical plan names Claude Sonnet 5.5.
"""
from functools import lru_cache

from anthropic import AnthropicFoundry

from coordinator.config import get_settings


class RefusalError(RuntimeError):
    pass


@lru_cache
def get_client() -> AnthropicFoundry:
    s = get_settings()
    if s.foundry_api_key:
        return AnthropicFoundry(resource=s.foundry_resource, api_key=s.foundry_api_key)
    from azure.identity import DefaultAzureCredential, get_bearer_token_provider

    provider = get_bearer_token_provider(DefaultAzureCredential(), s.foundry_token_scope)
    return AnthropicFoundry(resource=s.foundry_resource, azure_ad_token_provider=provider)


def is_configured() -> bool:
    return bool(get_settings().foundry_resource)


def complete(system: str, user: str, max_tokens: int = 16000) -> str:
    """One call, text back. Thinking stays adaptive (the model default); effort is configuration."""
    s = get_settings()
    response = get_client().messages.create(
        model=s.foundry_model,
        max_tokens=max_tokens,
        system=system,
        output_config={"effort": s.foundry_effort},
        messages=[{"role": "user", "content": user}],
    )
    if response.stop_reason == "refusal":
        raise RefusalError(f"model declined: {response.stop_details}")
    return "".join(block.text for block in response.content if block.type == "text")
