from fastapi import APIRouter, HTTPException, status
from fastapi.security import OAuth2PasswordRequestForm
from sqlalchemy import select

from app.api.deps import CurrentUser, DbSession
from app.core.security import create_access_token, hash_password, verify_password
from app.models import User
from app.schemas import RegisterRequest, TokenResponse, UserMe
from fastapi import Depends
from typing import Annotated

router = APIRouter(prefix="/auth", tags=["Auth"])


@router.post("/register", response_model=UserMe, status_code=status.HTTP_201_CREATED)
def register(payload: RegisterRequest, db: DbSession):
    email = str(payload.email).strip().lower()
    if db.scalar(select(User.id).where(User.email == email)):
        raise HTTPException(status_code=409, detail="Bu e-posta zaten kayitli")
    user = User(
        email=email,
        display_name=payload.display_name.strip(),
        password_hash=hash_password(payload.password),
    )
    db.add(user)
    try:
        db.commit()
    except Exception:
        db.rollback()
        # Ayrintili veritabani hatalarini istemciye aciklamiyoruz.
        raise HTTPException(status_code=409, detail="Kayit olusturulamadi")
    db.refresh(user)
    return user


@router.post("/token", response_model=TokenResponse)
def login(form: Annotated[OAuth2PasswordRequestForm, Depends()], db: DbSession):
    email = form.username.strip().lower()
    user = db.scalar(select(User).where(User.email == email))
    if not user or not verify_password(form.password, user.password_hash):
        raise HTTPException(
            status_code=401,
            detail="E-posta veya sifre hatali",
            headers={"WWW-Authenticate": "Bearer"},
        )
    return TokenResponse(access_token=create_access_token(user.id))


@router.get("/me", response_model=UserMe)
def whoami(current_user: CurrentUser):
    return current_user
