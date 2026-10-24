from functools import lru_cache

from pydantic import Field
from pydantic_settings import BaseSettings, SettingsConfigDict


class Settings(BaseSettings):
    model_config = SettingsConfigDict(env_file=".env", extra="ignore")

    database_url: str = "sqlite:///./data/kayip_esya.db"
    jwt_secret: str = ""
    jwt_access_minutes: int = Field(default=60, ge=5, le=1440)


@lru_cache
def get_settings() -> Settings:
    return Settings()
