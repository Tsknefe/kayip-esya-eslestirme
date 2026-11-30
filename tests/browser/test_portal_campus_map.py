"""Exercise the real Leaflet portal in Chromium with local API and tile fixtures."""

import base64
import os
import threading
import unittest
from functools import partial
from http.server import ThreadingHTTPServer
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright

from test_portal_live_sync import API, DATE, PORTAL, Handler, guid


TILE = base64.b64decode("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jR5kAAAAASUVORK5CYII=")
LOCATION = "Selçuk Üniversitesi Teknoloji Fakültesi"
LOST = guid(61)
PICKUP = guid(70)


class CampusMapTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        server = ThreadingHTTPServer(("127.0.0.1", 0), partial(Handler, directory=str(PORTAL)))
        threading.Thread(target=server.serve_forever, daemon=True).start()
        cls.addClassCleanup(server.server_close)
        cls.addClassCleanup(server.shutdown)
        cls.origin = f"http://127.0.0.1:{server.server_port}"
        playwright = sync_playwright().start()
        cls.addClassCleanup(playwright.stop)
        executable = os.environ.get("ADMIN_BROWSER_EXECUTABLE")
        cls.browser = playwright.chromium.launch(**(
            {"executable_path": executable} if executable else {"channel": "chrome"}))
        cls.addClassCleanup(cls.browser.close)

    def setUp(self):
        context = self.browser.new_context()
        self.addCleanup(context.close)
        self.page = context.new_page()
        self.tile_count = 0
        self.fail_tiles = False
        self.writes = []
        self.page.route(API + "/api/**", self.respond)
        self.page.route("https://tile.openstreetmap.org/**", self.tile)
        self.page.goto(self.origin + "/user-portal/")
        self.page.locator("#login-identifier").fill("map@example.test")
        self.page.locator('#login-form input[name="password"]').fill("synthetic-test")
        self.page.locator('#login-form button[type="submit"]').click()
        expect(self.page.locator("#workspace")).to_be_visible()

    def tile(self, route):
        self.tile_count += 1
        if self.fail_tiles:
            route.abort()
        else:
            route.fulfill(content_type="image/png", body=TILE)

    def respond(self, route):
        path = urlsplit(route.request.url).path.removeprefix("/api/v1")
        method = route.request.method
        lost = dict(id=LOST, title="<b>Kayıp kayıt</b>", reportType="Lost", status="Active",
                    category="Elektronik", locationText=LOCATION, latitude=38.024, longitude=32.505,
                    occurredAt=DATE)
        found = {**lost, "id": guid(62), "title": "Bulunan kayıt", "reportType": "Found",
                 "category": "Kırtasiye", "ownerId": "TEST-PRIVATE"}
        pickup = dict(id=PICKUP, name="Kampüs danışma", buildingName="A Blok",
                      isVerified=True, isActive=True, latitude=38.024, longitude=32.505)
        payloads = {
            "/auth/token": {"accessToken": "map-fixture"},
            "/auth/me": {"displayName": "Sentetik", "isStudent": False},
            "/reports/mine": [lost],
            f"/reports/{LOST}/map-location": lost,
            "/claims/mine": [], "/claims/received": [], "/notifications/unread-count": {"unreadCount": 0},
            "/reports/map-pins": [lost, lost, found, {**lost, "id": guid(63), "isHidden": True,
                                                       "title": "Gizli kayıt"}],
            "/pickup-locations/": [pickup, {**pickup, "id": guid(71), "name": "Yakın danışma",
                                           "longitude": 32.5055}],
            "/pickup-conversations/mine": [],
        }
        if method == "PATCH":
            self.writes.append((path, route.request.post_data_json))
        route.fulfill(status=200 if path in payloads or method == "OPTIONS" else 404,
                      json=payloads.get(path, {}), headers={
                          "Access-Control-Allow-Origin": self.origin,
                          "Access-Control-Allow-Headers": "authorization,content-type",
                          "Access-Control-Allow-Methods": "GET,POST,PATCH,OPTIONS"})

    def go(self, name):
        toggle = self.page.locator("#section-toggle")
        if toggle.is_visible() and toggle.get_attribute("aria-expanded") == "false":
            toggle.click()
        self.page.locator(f'#section-nav [data-page="{name}"]').click()

    def open_map(self):
        self.page.once("dialog", lambda dialog: dialog.accept())
        self.page.get_by_role("button", name="Haritayı aç (OpenStreetMap)").click()

    def test_mixed_group_keyboard_resize_zoom_and_filter(self):
        self.page.set_viewport_size({"width":390,"height":844})
        self.go("map")
        self.assertEqual(0, self.tile_count)
        self.open_map()
        markers = self.page.locator(".cj-marker-button")
        expect(markers).to_have_count(1)
        group = self.page.get_by_role("button", name="4 konum kaydı. Teslim noktası 2, Kayıp 1, Bulunan 1")
        expect(group).to_be_visible()
        group.press("Enter")
        popup = self.page.locator(".cj-marker-popup")
        expect(popup.locator("li")).to_have_count(4)
        expect(popup).to_contain_text("<b>Kayıp kayıt</b>")
        expect(popup.locator("b")).to_have_count(0)
        expect(popup).not_to_contain_text("TEST-PRIVATE")
        self.assertEqual(2, popup.locator("button").count())
        lost = popup.get_by_text("Kayıp: <b>Kayıp kayıt</b>", exact=True)
        lost.press("Enter")
        expect(popup.locator("details[open] p")).to_contain_text("Yaklaşık konum, sahiplik kanıtı değildir.")
        self.page.keyboard.press("Escape")
        expect(popup).to_have_count(0)
        expect(group).to_be_focused()
        expect(group).to_have_attribute("aria-expanded", "false")
        group.press("Space")
        expect(group).to_have_attribute("aria-expanded", "true")
        self.page.keyboard.press("Escape")
        expect(popup).to_have_count(0)
        self.page.set_viewport_size({"width":780,"height":800})
        expect(markers).to_have_count(1)
        self.page.get_by_role("button", name="Zoom in").click()
        expect(markers).to_have_count(2)
        self.page.get_by_role("button", name="Zoom out").click()
        expect(markers).to_have_count(1)
        self.page.locator("#campus-category").select_option("Elektronik")
        expect(self.page.get_by_role("button", name="3 konum kaydı. Teslim noktası 2, Kayıp 1")).to_be_visible()
        self.page.locator("#campus-kind").select_option("Found")
        expect(markers).to_have_count(0)
        self.page.locator("#campus-category").select_option("")
        expect(self.page.get_by_role("button", name="Bulunan: Bulunan kayıt")).to_be_visible()
        self.page.locator("#campus-kind").select_option("pickup")
        self.page.get_by_role("button", name="2 konum kaydı. Teslim noktası 2").press("Enter")
        popup.get_by_text("Teslim noktası: Kampüs danışma", exact=True).press("Enter")
        popup.get_by_role("button", name="Teslim noktasıyla mesajlaş").click()
        expect(self.page.locator("#workspace h1")).to_have_text("Teslim noktası mesajları")

    def test_directory_consent_and_missing_tile_fallback(self):
        self.go("map")
        search = self.page.get_by_label("Kampüs konumu veya eski adı")
        search.fill("Teknik Eğitim Fakültesi")
        search.press("Enter")
        expect(self.page.get_by_text("Aynı bina olduğu doğrulanmadı.", exact=False)).to_be_visible()
        expect(self.page.get_by_role("button", name="Kampüs haritasında göster")).to_be_hidden()
        self.assertEqual(0, self.tile_count)
        search.fill("Alaaddin Keykubat Kampüsü")
        search.press("Enter")
        center = self.page.get_by_role("button", name="Kampüs haritasında göster")
        expect(center).to_be_visible()
        self.page.once("dialog", lambda dialog: dialog.dismiss())
        center.click()
        self.assertEqual(0, self.tile_count)
        self.fail_tiles = True
        self.page.once("dialog", lambda dialog: dialog.accept())
        center.click()
        expect(self.page.get_by_text("Harita altlığı yüklenemedi.", exact=False)).to_be_visible(timeout=12000)
        expect(self.page.locator("#campus-location-list")).to_be_visible()
        expect(self.page.get_by_text("Altlık © OpenStreetMap katkıda bulunanlar.", exact=False)).to_be_visible()
        self.assertGreater(self.tile_count, 0)

    def test_owner_location_lookup_is_internal_and_picker_posts_rounded_pair(self):
        self.go("mine")
        self.page.locator(".journey-report-summary").click()
        self.page.get_by_text("Harita ve konum", exact=True).click()
        self.page.get_by_role("button", name="Haritada ara").click()
        expect(self.page.get_by_text("Fakülte binasının koordinatı doğrulanmadı.", exact=False)).to_be_visible()
        self.assertEqual(0, self.tile_count)
        self.go("mine")
        self.page.locator(".journey-report-summary").click()
        self.page.get_by_text("Harita ve konum", exact=True).click()
        self.page.get_by_role("button", name="Harita konumunu seç / düzenle").click()
        self.page.once("dialog", lambda dialog: dialog.accept())
        self.page.get_by_role("button", name="Konumu haritada seç").click()
        self.page.locator(".report-map-edit .leaflet-container").click(position={"x":145,"y":124})
        expect(self.page.get_by_text("Paylaşılacak yaklaşık konum:", exact=False)).to_be_visible()
        self.assertEqual([], self.writes)
        self.page.once("dialog", lambda dialog: dialog.accept())
        self.page.get_by_role("button", name="Seçilen yaklaşık konumu kaydet").click()
        expect(self.page.get_by_text("Yaklaşık harita konumu kaydedildi.")).to_be_visible()
        self.assertEqual(1, len(self.writes))
        path, coordinates = self.writes[0]
        self.assertEqual(f"/reports/{LOST}/map-location", path)
        self.assertEqual({"latitude", "longitude"}, coordinates.keys())
        for value in coordinates.values():
            self.assertEqual(round(value, 3), value)
