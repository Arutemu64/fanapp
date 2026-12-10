import pytest

from fanfan.adapters.profanity.filter import ProfanityFilter

pytestmark = pytest.mark.unit


@pytest.fixture(scope="module")
def profanity_filter() -> ProfanityFilter:
    return ProfanityFilter()


@pytest.mark.parametrize(
    "value",
    [
        "хуй",
        "пиздец",
        "ХуЙло",
        "х.у.й",
        "хуууй",
        "пизд@",
        "xуй",
        "pizda",
        "fuck",
        "ебанько",
    ],
)
def test_detects_profanity(profanity_filter: ProfanityFilter, value: str) -> None:
    assert profanity_filter.contains_profanity(value) is True


@pytest.mark.parametrize(
    "value",
    [
        "tester",
        "anime_fan_2026",
        "Светлана",
        "команда",
        "требовать",
        "",
    ],
)
def test_allows_clean_text(profanity_filter: ProfanityFilter, value: str) -> None:
    assert profanity_filter.contains_profanity(value) is False
