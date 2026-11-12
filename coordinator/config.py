"""Settings, read from the environment. In Azure the secrets are resolved from Key Vault at start-up."""
from functools import lru_cache

from pydantic_settings import BaseSettings, SettingsConfigDict


class Settings(BaseSettings):
    model_config = SettingsConfigDict(env_file=".env", extra="ignore")

    app_env: str = "local"
    connectors_mode: str = "fake"  # fake | http
    connectors_url: str = "http://localhost:8001"

    # Model provider (session 3): Claude is only offered in some regions (US, Sweden Central) and Solar Africa's
    # subscription does not allow it yet. "azure_openai" is the fallback until that is solved: same calls,
    # no web search (online research is then off).
    llm_provider: str = "foundry_claude"  # foundry_claude | azure_openai
    azure_openai_endpoint: str = ""  # https://<resource>.openai.azure.com
    azure_openai_deployment: str = ""  # the model deployment name
    azure_openai_api_version: str = "2024-10-21"
    azure_openai_api_key: str = ""  # local only; managed identity in Azure

    foundry_resource: str = ""
    foundry_model: str = "claude-sonnet-5-5"
    foundry_effort: str = "medium"
    foundry_api_key: str = ""
    foundry_token_scope: str = "https://cognitiveservices.azure.com/.default"  # [confirm] for the Foundry deployment

    monday_board_id: str = ""
    xco_escalation_user_id: str = ""  # Rethabile's Monday user id: tagged on every compliance flag
    monday_exco_approver_ids: str = ""  # Monday user ids that may decide a flag on the item; Rethabile is always included
    stale_after_days: int = 7  # R-010: a screening waiting this long is raised on the item
    due_soon_days: int = 3
    checkpoint_postgres_url: str = ""

    # Compliance & KYC (session 3)
    annexure_a_path: str = ""  # SharePoint path of Annexure A, e.g. "Environmental Screenings/Annexure A.docx"
    web_research_enabled: bool = True  # supplementary online research (ADR-47); needs the model
    research_backend: str = "tavily"  # tavily (tools, any provider) | foundry (Claude's web search) | off
    slack_signing_secret: str = ""  # verifies Slack events (Key Vault: slack-signing-secret)
    slack_exco_channel_id: str = ""  # the existing EXCO channel
    exco_approver_slack_ids: str = ""  # comma separated; empty = anyone in the channel may give the okay
    jobs_token: str = ""
    # Monday OAuth (session 3): the app's signing secret verifies webhooks; the public URL builds the callback
    monday_signing_secret: str = ""
    public_url: str = ""  # e.g. https://<coordinator-fqdn>  # bearer token for /jobs/* (monitoring, EXCO polling) and /webhooks/searchworks

    # Fields the Coordinator needs before it can plan (Appendix B of the technical plan). [confirm with Gabby]
    required_fields: tuple[str, ...] = (  # R-005: contract type and description are asked for, never blocking
        "site_id", "site_name", "screening_type", "spatial_data", "footprint", "property", "infrastructure",
        "company_name", "company_registration", "sales_rep", "engineering_rep",
    )


    @property
    def monday_exco_approvers(self) -> list[str]:
        ids = [self.xco_escalation_user_id] + [x.strip() for x in self.monday_exco_approver_ids.split(",")]
        return list(dict.fromkeys(x for x in ids if x))

    @property
    def exco_approvers(self) -> set[str]:
        return {x.strip() for x in self.exco_approver_slack_ids.split(",") if x.strip()}


@lru_cache
def get_settings() -> Settings:
    return Settings()
