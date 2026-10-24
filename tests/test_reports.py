def test_create_list_and_update_status(client, create_user, report_data):
    headers = create_user("a@example.com")
    created = client.post("/api/v1/reports", json=report_data, headers=headers)
    assert created.status_code == 201, created.text
    report_id = created.json()["id"]
    own_list = client.get("/api/v1/reports", headers=headers)
    assert own_list.status_code == 200
    assert len(own_list.json()) == 1
    changed = client.patch(
        f"/api/v1/reports/{report_id}/status", json={"status": "RESOLVED"}, headers=headers
    )
    assert changed.status_code == 200
    assert changed.json()["status"] == "RESOLVED"


def test_other_user_cannot_read_or_modify(client, create_user, report_data):
    a = create_user("a@example.com")
    b = create_user("b@example.com")
    report_id = client.post("/api/v1/reports", json=report_data, headers=a).json()["id"]
    assert client.get(f"/api/v1/reports/{report_id}", headers=b).status_code == 404
    assert client.patch(
        f"/api/v1/reports/{report_id}/status", json={"status": "RESOLVED"}, headers=b
    ).status_code == 404


def test_date_must_contain_timezone(client, create_user, report_data):
    headers = create_user("a@example.com")
    report_data["occurred_at"] = "2026-10-20T12:00:00"
    response = client.post("/api/v1/reports", json=report_data, headers=headers)
    assert response.status_code == 422
