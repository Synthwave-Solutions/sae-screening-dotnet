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
    xco_escalation_user_id: str = ""
    checkpoint_postgres_url: str = ""

    # Fields the Coordinator needs before it can plan (Appendix B of the technical plan). [confirm with Gabby]
    required_fields: tuple[str, ...] = (
        "site_id",
        "site_name",
        "screening_type",
        "spatial_data",
        "footprint",
        "company_name",
        "company_registration",
        "sales_rep",
        "engineering_rep",
    )


@lru_cache
def get_settings() -> Settings:
    return Settings()
