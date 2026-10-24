"""Ilk surumde aciklanabilir kural tabanli benzerlik; ML modeli degildir."""

import re
import unicodedata
from datetime import datetime, timezone

from app.models import Report

_WEIGHTS = {
    "category": 0.30,
    "color": 0.17,
    "brand": 0.12,
    "location_text": 0.16,
    "title": 0.15,
    "occurred_at": 0.10,
}


def normalize(value: str | None) -> str:
    if not value:
        return ""
    value = value.strip().casefold().replace("ı", "i")
    value = unicodedata.normalize("NFKD", value)
    value = "".join(char for char in value if not unicodedata.combining(char))
    return " ".join(re.findall(r"[a-z0-9]+", value))


def token_similarity(left: str | None, right: str | None) -> float:
    a = set(normalize(left).split())
    b = set(normalize(right).split())
    if not a or not b:
        return 0.0
    return len(a & b) / len(a | b)


def same(left: str | None, right: str | None) -> float:
    a, b = normalize(left), normalize(right)
    return float(bool(a and b and a == b))


def _utc(dt: datetime) -> datetime:
    return dt.replace(tzinfo=timezone.utc) if dt.tzinfo is None else dt.astimezone(timezone.utc)


def time_similarity(left: datetime, right: datetime) -> float:
    hours = abs((_utc(left) - _utc(right)).total_seconds()) / 3600
    return max(0.0, 1 - hours / (7 * 24))


def similarity(a: Report, b: Report) -> float:
    if a.report_type == b.report_type or normalize(a.category) != normalize(b.category):
        return 0.0
    signals = {
        "category": 1.0,
        "color": same(a.color, b.color),
        "brand": same(a.brand, b.brand),
        "location_text": token_similarity(a.location_text, b.location_text),
        "title": token_similarity(a.title, b.title),
        "occurred_at": time_similarity(a.occurred_at, b.occurred_at),
    }
    # Eksik renk/marka bilgisi otomatik 'eslesti' sayilmaz.
    return round(sum(_WEIGHTS[k] * signals[k] for k in _WEIGHTS), 4)
