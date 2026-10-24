from datetime import datetime, timezone

from pydantic import BaseModel, ConfigDict, EmailStr, Field, field_validator

from app.models import ReportStatus, ReportType


class RegisterRequest(BaseModel):
    email: EmailStr
    display_name: str = Field(min_length=2, max_length=80)
    password: str = Field(min_length=8, max_length=128)

    @field_validator("display_name")
    @classmethod
    def check_name(cls, value: str) -> str:
        value = value.strip()
        if len(value) < 2:
            raise ValueError("Gorunen ad en az iki karakter olmalidir")
        return value


class UserPublic(BaseModel):
    model_config = ConfigDict(from_attributes=True)
    id: str
    display_name: str
    # E-posta sadece /me uzerinden, oturum sahibine gosterilir.


class UserMe(UserPublic):
    email: EmailStr


class TokenResponse(BaseModel):
    access_token: str
    token_type: str = "bearer"


class ReportFields(BaseModel):
    model_config = ConfigDict(str_strip_whitespace=True)

    report_type: ReportType
    category: str = Field(min_length=2, max_length=60)
    title: str = Field(min_length=3, max_length=120)
    description: str = Field(default="", max_length=2000)
    color: str | None = Field(default=None, max_length=40)
    brand: str | None = Field(default=None, max_length=60)
    location_text: str = Field(min_length=3, max_length=140)
    occurred_at: datetime

class ReportCreate(ReportFields):
    @field_validator("occurred_at")
    @classmethod
    def aware_date(cls, value: datetime) -> datetime:
        if value.tzinfo is None or value.utcoffset() is None:
            raise ValueError("occurred_at saat dilimi icermelidir (orn. +03:00 veya Z)")
        return value


class ReportOut(ReportFields):
    model_config = ConfigDict(from_attributes=True)
    id: str
    status: ReportStatus
    created_at: datetime

    @field_validator("occurred_at", "created_at", mode="before")
    @classmethod
    def restore_utc(cls, value: datetime) -> datetime:
        return value.replace(tzinfo=timezone.utc) if value.tzinfo is None else value



class ReportStatusUpdate(BaseModel):
    status: ReportStatus


class MatchPreview(BaseModel):
    id: str
    report_type: ReportType
    category: str
    title: str
    color: str | None
    brand: str | None
    location_text: str
    occurred_at: datetime

    @field_validator("occurred_at", mode="before")
    @classmethod
    def restore_utc(cls, value: datetime) -> datetime:
        return value.replace(tzinfo=timezone.utc) if value.tzinfo is None else value


class MatchOut(BaseModel):
    score: float = Field(ge=0, le=1)
    candidate: MatchPreview
