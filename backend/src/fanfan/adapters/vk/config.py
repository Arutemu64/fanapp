from pydantic import BaseModel, PositiveInt, SecretStr, model_validator


class VkConfig(BaseModel):
    client_id: str = ""
    client_secret: SecretStr = SecretStr("")
    group_token: SecretStr = SecretStr("")
    group_id: PositiveInt | None = None

    @model_validator(mode="after")
    def _check_group(self) -> VkConfig:
        if bool(self.group_token) != bool(self.group_id):
            msg = "Configure VK__GROUP_TOKEN and VK__GROUP_ID together"
            raise ValueError(msg)
        return self

    @property
    def oauth_ready(self) -> bool:
        if self.client_id.strip() in {"", "your-vk-app-id"}:
            return False
        return self.client_secret.get_secret_value().strip() not in {
            "",
            "your-vk-protected-key",
        }

    @property
    def notifications_ready(self) -> bool:
        return self.group_token.get_secret_value().strip() not in {
            "",
            "your-vk-group-token",
        }
