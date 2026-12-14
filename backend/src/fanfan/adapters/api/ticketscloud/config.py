from pydantic import BaseModel, Field, SecretStr


class TCloudConfig(BaseModel):
    api_key: SecretStr = Field(min_length=1)
    webhook_secret: SecretStr | None = None
