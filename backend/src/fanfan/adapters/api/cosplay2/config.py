from pydantic import BaseModel, Field, SecretStr


class Cosplay2Config(BaseModel):
    event_id: int
    subdomain: str = Field(min_length=1)
    api_key: str = Field(min_length=1)
    api_secret: SecretStr = Field(min_length=1)

    def build_api_base_url(self) -> str:
        return f"https://{self.subdomain}.cosplay2.ru/api/"
