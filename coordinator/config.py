"""Settings, read from the environment. In Azure the secrets are resolved from Key Vault at start-up."""
from functools import lru_cache

from pydantic_settings import BaseSettings, SettingsConfigDict


class Settings(BaseSettings):
    model_config = SettingsConfigDict(env_file=".env", extra="ignore")

    app_env: str = "local"
    connectors_mode: str = "fake"  # fake | http
    connectors_url: str = "http://localhost:8001"

    foundry_resource: str = ""
    foundry_model: str = "claude-sonnet-5-5"
    foundry_effort: str = "medium"
    foundry_api_key: str = ""
    foundry_token_scope: str = "https://cognitiveservices.azure.com/.default"  # [confirm] for the Foundry deployment

    monday_board_id: str = ""
    xco_escalation_user_id: str = ""  # Rethabile's Monday user id: tagged on every compliance flag
    checkpoint_postgres_url: str = ""

    # Compliance & KYC (session 3)
    annexure_a_path: str = ""  # SharePoint path of Annexure A, e.g. "Environmental Screenings/Annexure A.docx"
    web_research_enabled: bool = True  # online research for KYC (CK-D05); needs the model
    slack_signing_secret: str = ""  # verifies Slack events (Key Vault: slack-signing-secret)
    slack_exco_channel_id: str = ""  # the existing EXCO channel
    exco_approver_slack_ids: str = ""  # comma separated; empty = anyone in the channel may give the okay
    jobs_token: str = ""  # bearer token for /jobs/* (monitoring, EXCO polling) and /webhooks/searchworks

    # Fields the Coordinator needs before it can plan (Appendix B of the technical plan). [confirm with Gabby]
    required_fields: tuple[str, ...] = (
        "site_id",
        "site_name",
        "screening_type",
        "spatial_data",
        "footprint",
        "company_name",
        "company_registration",
        "contract_type",
        "project_description",
        "sales_rep",
        "engineering_rep",
    )


    @property
    def exco_approvers(self) -> set[str]:
        return {x.strip() for x in self.exco_approver_slack_ids.split(",") if x.strip()}


@lru_cache
def get_settings() -> Settings:
    return Settings()
