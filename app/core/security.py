from datetime import datetime, timedelta, timezone

import jwt
from argon2 import PasswordHasher
from argon2.exceptions import InvalidHashError, VerificationError

from app.core.config import get_settings

_password_hasher = PasswordHasher()
ALGORITHM = "HS256"


def hash_password(password: str) -> str:
    return _password_hasher.hash(password)


def verify_password(password: str, password_hash: str) -> bool:
    try:
        return _password_hasher.verify(password_hash, password)
    except (VerificationError, InvalidHashError):
        return False


def create_access_token(user_id: str) -> str:
    settings = get_settings()
    if len(settings.jwt_secret) < 32:
        raise RuntimeError("JWT_SECRET en az 32 karakter olmalidir; .env dosyanizi kontrol edin")
    now = datetime.now(timezone.utc)
    return jwt.encode(
        {
            "sub": user_id,
            "iat": now,
            "exp": now + timedelta(minutes=settings.jwt_access_minutes),
            "type": "access",
        },
        settings.jwt_secret,
        algorithm=ALGORITHM,
    )


def parse_access_token(token: str) -> str | None:
    settings = get_settings()
    if len(settings.jwt_secret) < 32:
        return None
    try:
        payload = jwt.decode(
            token,
            settings.jwt_secret,
            algorithms=[ALGORITHM],
            options={"require": ["sub", "exp", "type"]},
        )
    except jwt.InvalidTokenError:
        return None
    sub = payload.get("sub")
    if payload.get("type") != "access" or not isinstance(sub, str) or not sub:
        return None
    return sub
