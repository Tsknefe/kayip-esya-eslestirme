import os

os.environ["JWT_SECRET"] = "only-for-tests-0123456789-abcdefghijklmnopqrstuvwxyz"

import pytest
from fastapi.testclient import TestClient
from sqlalchemy import create_engine
from sqlalchemy.orm import Session
from sqlalchemy.pool import StaticPool

from app.db import Base, get_db
from app.main import app
from app import models  # noqa: F401


@pytest.fixture
def client():
    engine = create_engine(
        "sqlite+pysqlite://",
        connect_args={"check_same_thread": False},
        poolclass=StaticPool,
    )
    Base.metadata.create_all(engine)

    def override_get_db():
        with Session(engine) as session:
            yield session

    app.dependency_overrides[get_db] = override_get_db
    with TestClient(app) as client:
        yield client
    app.dependency_overrides.clear()
    engine.dispose()


@pytest.fixture
def create_user(client):
    def create(email: str):
        password = "GucluSifre123!"
        register = client.post(
            "/api/v1/auth/register",
            json={"email": email, "display_name": "Test Kullanıcısı", "password": password},
        )
        assert register.status_code == 201, register.text
        login = client.post("/api/v1/auth/token", data={"username": email, "password": password})
        assert login.status_code == 200, login.text
        return {"Authorization": f"Bearer {login.json()['access_token']}"}
    return create


@pytest.fixture
def report_data():
    return {
        "report_type": "LOST",
        "category": "Kulaklık",
        "title": "Siyah Sony kulaklık",
        "description": "Şarj kutusu ile birlikte",
        "color": "Siyah",
        "brand": "Sony",
        "location_text": "Teknoloji Fakültesi Kütüphane",
        "occurred_at": "2026-10-20T12:00:00+03:00",
    }
