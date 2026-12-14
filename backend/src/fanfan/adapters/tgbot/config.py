from pydantic import BaseModel, Field, SecretStr


class TelegramConfig(BaseModel):
    username: str | None = Field(default=None, pattern=r"^[a-zA-Z0-9_]{5,32}$")
    client_id: str = ""
    client_secret: SecretStr = SecretStr("")
    token: SecretStr = SecretStr("")

    @property
    def oauth_ready(self) -> bool:
        if not self.client_id.strip():
            return False
        return self.client_secret.get_secret_value().strip() not in {
            "",
            "replace-with-client-secret",
        }

    @property
    def notifications_ready(self) -> bool:
        return self.token.get_secret_value().strip() not in {
            "",
            "1234567890:replace-with-bot-token",
        }
