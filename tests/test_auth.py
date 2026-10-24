def test_register_login_and_me(client, create_user):
    headers = create_user("ogrenci@example.com")
    response = client.get("/api/v1/auth/me", headers=headers)
    assert response.status_code == 200
    assert response.json()["email"] == "ogrenci@example.com"
    assert "password_hash" not in response.json()


def test_duplicate_email_rejected(client, create_user):
    create_user("tekrar@example.com")
    response = client.post(
        "/api/v1/auth/register",
        json={"email": "TEKRAR@example.com", "display_name": "Deneme", "password": "TestPass123!"},
    )
    assert response.status_code == 409


def test_protected_requires_auth(client):
    assert client.get("/api/v1/reports").status_code == 401
    assert client.get("/api/v1/reports", headers={"Authorization": "Bearer fake"}).status_code == 401


def test_weak_password_rejected(client):
    response = client.post(
        "/api/v1/auth/register",
        json={"email": "zayif@example.com", "display_name": "Test", "password": "123"},
    )
    assert response.status_code == 422
