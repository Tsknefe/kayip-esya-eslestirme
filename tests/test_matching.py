from app.services.matching import normalize, token_similarity


def test_turkish_text_normalization():
    assert normalize("KÜTÜPHANE / Şarj KUTUSU") == "kutuphane sarj kutusu"
    assert token_similarity("Teknoloji Fakültesi Kütüphane", "Kütüphane") > 0


def test_matches_only_active_opposite_type_and_other_users(client, create_user, report_data):
    a = create_user("kaybeden@example.com")
    b = create_user("bulan@example.com")
    lost_id = client.post("/api/v1/reports", json=report_data, headers=a).json()["id"]
    found_payload = {**report_data, "report_type": "FOUND", "title": "Sony siyah kulaklık"}
    found = client.post("/api/v1/reports", json=found_payload, headers=b)
    assert found.status_code == 201, found.text
    found_id = found.json()["id"]
    # Ayni kullanicinin kendi buluntu kaydina eslesme onerilmeyecek.
    client.post("/api/v1/reports", json=found_payload, headers=a)
    result = client.get(f"/api/v1/reports/{lost_id}/matches", headers=a)
    assert result.status_code == 200, result.text
    assert [x["candidate"]["id"] for x in result.json()] == [found_id]
    assert result.json()[0]["score"] >= 0.75
    assert "description" not in result.json()[0]["candidate"]
    assert "owner_id" not in result.json()[0]["candidate"]

    client.patch(f"/api/v1/reports/{found_id}/status", json={"status": "RESOLVED"}, headers=b)
    assert client.get(f"/api/v1/reports/{lost_id}/matches", headers=a).json() == []


def test_cannot_look_up_someone_elses_matches(client, create_user, report_data):
    a = create_user("a@example.com")
    b = create_user("b@example.com")
    rid = client.post("/api/v1/reports", json=report_data, headers=a).json()["id"]
    assert client.get(f"/api/v1/reports/{rid}/matches", headers=b).status_code == 404


def test_matches_cannot_disable_minimum_score(client, create_user, report_data):
    auth = create_user("a@example.com")
    rid = client.post("/api/v1/reports", json=report_data, headers=auth).json()["id"]
    response = client.get(f"/api/v1/reports/{rid}/matches?min_score=0", headers=auth)
    assert response.status_code == 422
