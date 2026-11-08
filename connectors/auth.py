"""Secrets and identities: Key Vault through managed identity in Azure, environment variables locally."""
import os
from functools import lru_cache

from azure.identity import ClientSecretCredential, DefaultAzureCredential


@lru_cache
def secret(name: str) -> str:
    """Key Vault secret `name` (e.g. monday-api-key), or env var NAME_WITH_UNDERSCORES for local runs."""
    env = os.getenv(name.upper().replace("-", "_"))
    if env:
        return env
    vault = os.environ["KEY_VAULT_URL"]
    from azure.keyvault.secrets import SecretClient

    return SecretClient(vault_url=vault, credential=DefaultAzureCredential()).get_secret(name).value


@lru_cache
def graph_credential() -> ClientSecretCredential:
    """The app registration + service principal with Graph Sites.Selected (ADR-16)."""
    return ClientSecretCredential(
        tenant_id=os.environ["GRAPH_TENANT_ID"],
        client_id=os.environ["GRAPH_CLIENT_ID"],
        client_secret=secret("graph-client-secret"),
    )
