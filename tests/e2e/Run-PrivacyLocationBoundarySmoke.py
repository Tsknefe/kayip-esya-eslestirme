"""Disposable SQLite HTTP checks for report coordinate publication."""
import contextlib
from datetime import datetime, timezone
from pathlib import Path
import runpy
import secrets
import sqlite3
import tempfile
import uuid

h = runpy.run_path(str(Path(__file__).with_name("Run-PrivacyPhotoBoundarySmoke.py")))
server, request, register, require, http = (h[k] for k in ("server","request","register","require","http"))
ROUTE = h["ROUTE"]
REPORTS = "/api/v1/reports"
PINS = REPORTS + "/map-pins"
PICKUP = "/api/v1/pickup-locations/"
COORDS = {"latitude":38.0244,"longitude":32.5054}
CLEAR = {"latitude":None,"longitude":None}


def main():
    with tempfile.TemporaryDirectory(prefix="ke-location-boundary-") as folder:
        temp = Path(folder)
        db = temp / "test.db"
        secret = secrets.token_urlsafe(48)
        password = "synthetic-" + secrets.token_hex(16)
        data = {"reportType":"Lost","category":"Çanta","title":"Sentetik harita çantası",
                "locationText":"Test kampüsü","occurredAt":datetime.now(timezone.utc).isoformat()}
        pickup = str(uuid.uuid4()).upper()
        with server(temp,db,secret,"Development","false","false") as base:
            registration,_ = request(base,"/api/v1/auth/registration-documents",200)
            a = register(base,"location-a@example.test",password,registration)
            b = register(base,"location-b@example.test",password,registration)
            old = http(base,REPORTS+"/","POST",201,a,dict(data,**COORDS))
            closed = http(base,REPORTS+"/","POST",201,a,dict(data,title="Sentetik kapalı çanta",**COORDS))
            hidden = http(base,REPORTS+"/","POST",201,a,dict(data,title="Sentetik gizli çanta",**COORDS))
            source = REPORTS+"/"+old["id"]
            closed_route = REPORTS+"/"+closed["id"]
            hidden_route = REPORTS+"/"+hidden["id"]
            require(old["latitude"]==38.024 and old["longitude"]==32.505,"legacy rounding unchanged")
            http(base,closed_route+"/status","PATCH",200,a,{"status":"Cancelled"})
            with contextlib.closing(sqlite3.connect(db)) as conn:
                conn.execute('UPDATE "Reports" SET "IsHidden"=1 WHERE lower("Id")=?',(hidden["id"].lower(),))
                conn.execute('INSERT INTO "PickupLocations" ("Id","Name","BuildingName","Latitude","Longitude",'
                             '"IsVerified","IsActive","CreatedAtUtc") VALUES (?,?,?,?,?,1,1,?)',
                             (pickup,"Sentetik teslim noktası","Test binası",38.025,32.506,
                              datetime.now(timezone.utc).strftime("%Y-%m-%d %H:%M:%S")))
                conn.commit()
            pins = http(base,PINS,"GET",200,b)
            require([p["id"] for p in pins]==[old["id"]],"legacy active coordinate published; closed and hidden excluded")
            catalog = http(base,PICKUP,"GET",200,b)
            require(any(p["id"].lower()==pickup.lower() for p in catalog),"legacy verified pickup point visible")

        with server(temp,db,secret,"Development","true","true") as base:
            def hidden_pins():
                for token in (a,b):
                    pins,cache = request(base,PINS,200,token)
                    require(pins==[] and "no-store" in cache.lower(),"restricted map empty and not cacheable")
            hidden_pins()
            http(base,PINS,"GET",401)
            http(base,REPORTS+"/","POST",403,a,dict(data,**COORDS))
            http(base,REPORTS+"/","POST",400,a,dict(data,latitude=38.0))
            new = http(base,REPORTS+"/","POST",201,a,data)
            require(new["latitude"] is None and new["longitude"] is None,"report without coordinates remains available")
            new_route = REPORTS+"/"+new["id"]
            http(base,new_route+"/map-location","PATCH",403,a,COORDS)
            http(base,source+"/map-location","PATCH",403,a,COORDS)
            http(base,source+"/map-location","PATCH",404,b,CLEAR)
            http(base,source+"/map-location","PATCH",401,None,CLEAR)
            http(base,source,"GET",404,b)
            docs,_ = request(base,ROUTE+"/documents",200,a)
            doc = next(d for d in docs["documents"] if d["purpose"]=="ApproximateLocationPublication")
            request(base,ROUTE+"/3/grant",200,a,{"expectedRevision":0,"documentVersion":doc["version"],
                "documentSha256":doc["sha256"],"confirmed":True})
            http(base,REPORTS+"/","POST",403,a,dict(data,**COORDS))
            http(base,new_route+"/map-location","PATCH",403,a,COORDS)
            hidden_pins()
            request(base,ROUTE+"/3/withdraw",200,a,{"expectedRevision":1})
            hidden_pins()
            owner = http(base,source,"GET",200,a)
            require(owner["latitude"]==38.024 and owner["longitude"]==32.505,
                    "previous coordinates retained privately until owner removal")
            for route in (source,closed_route,hidden_route):
                cleared = http(base,route+"/map-location","PATCH",200,a,CLEAR)
                require(cleared["latitude"] is None and cleared["longitude"] is None,
                        "owner removal works regardless of report lifecycle")
            hidden_pins()
            catalog = http(base,PICKUP,"GET",200,b)
            require(any(p["id"].lower()==pickup.lower() and p["latitude"]==38.025 for p in catalog),
                    "verified pickup location remains visible in restricted mode")
            with contextlib.closing(sqlite3.connect(db.as_uri()+"?mode=ro",uri=True)) as conn:
                require(conn.execute('SELECT count(*) FROM "Reports"').fetchone()[0]==4,
                        "blocked creates inserted no reports")
                require(conn.execute('SELECT count(*) FROM "Reports" WHERE "Latitude" IS NOT NULL OR "Longitude" IS NOT NULL').fetchone()[0]==0,
                        "all removed coordinates durably null")
                require(conn.execute("PRAGMA integrity_check").fetchone()[0]=="ok","database integrity")
        with server(temp,db,secret,"Development","false","false") as base:
            require(http(base,PINS,"GET",200,b)==[],"removed coordinates do not reappear after legacy restart")
    print("PHASE 6.05E LOCATION BOUNDARY PASSED",flush=True)


if __name__=="__main__":
    main()
