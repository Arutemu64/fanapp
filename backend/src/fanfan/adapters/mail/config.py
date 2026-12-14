from pydantic import BaseModel, Field, NameEmail, PositiveInt, SecretStr


class MailConfig(BaseModel):
    username: str = Field(min_length=1)
    password: SecretStr = Field(min_length=1)
    host: str = Field(min_length=1)
    port: int = Field(ge=1, le=65535)

    sender: NameEmail

    timeout: PositiveInt = 10
