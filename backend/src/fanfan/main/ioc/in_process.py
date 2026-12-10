from dishka import Provider, Scope, provide, provide_all

from fanfan.adapters.auth.password_hasher import PasswordHasher
from fanfan.adapters.html.sanitizer import HtmlSanitizer
from fanfan.adapters.jinja.factory import JinjaEnvironment, create_jinja_env
from fanfan.adapters.jinja.renderer import TemplateRenderer
from fanfan.adapters.profanity.filter import ProfanityFilter


class InProcessProvider(Provider):
    scope = Scope.APP

    @provide
    def get_stream_jinja_env(self) -> JinjaEnvironment:
        return create_jinja_env()

    helpers = provide_all(
        HtmlSanitizer, PasswordHasher, ProfanityFilter, TemplateRenderer
    )
