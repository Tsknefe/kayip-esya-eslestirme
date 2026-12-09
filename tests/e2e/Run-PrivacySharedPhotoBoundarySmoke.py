"""Verify a genuinely published synthetic legacy copy is hidden in restricted mode."""
from datetime import datetime, timezone
from pathlib import Path
import runpy
import secrets
import tempfile

h = runpy.run_path(str(Path(__file__).with_name("Run-PrivacyPhotoBoundarySmoke.py")))
server, request, register, require, http, fake_model = (
    h[k] for k in ("server","request","register","require","http","fake_model"))
ROUTE = h["ROUTE"]


def main():
    with tempfile.TemporaryDirectory(prefix="ke-share-boundary-") as folder, fake_model(privacy_scan=True) as (model,calls):
        temp = Path(folder)
        db = temp / "test.db"
        secret = secrets.token_urlsafe(48)
        password = "synthetic-" + secrets.token_hex(16)
        with server(temp,db,secret,"Development","false","false",fake_model_origin=model) as base:
            registration,_ = request(base,"/api/v1/auth/registration-documents",200)
            a = register(base,"share-a@example.test",password,registration)
            b = register(base,"share-b@example.test",password,registration)
            report = http(base,"/api/v1/reports/","POST",201,a,{
                "reportType":"Lost","category":"Çanta","title":"Sentetik çanta",
                "locationText":"Test kampüsü","occurredAt":datetime.now(timezone.utc).isoformat()})
            route = "/api/v1/reports/"+report["id"]+"/photo"
            http(base,route+"/","POST",201,a,upload=True)
            http(base,route+"/share/prepare","POST",200,a,{"rectangles":[]})
            http(base,route+"/share/publish","POST",200,a,{"confirmManualReview":True})
            require(http(base,route+"/shared","GET",200,b).startswith(b"\xff\xd8"),
                    "legacy positive control: published JPEG accessible to another user")
            require(calls == [("/api/chat",True)],"publication performed one fake privacy scan")
        shared = list((temp/"photos").glob("*.shared.jpg"))
        require(len(shared)==1,"pre-existing published file exists")
        with server(temp,db,secret,"Development","true","true",fake_model_origin=model) as base:
            for token in (a,b):
                http(base,route+"/shared","GET",404,token)
            http(base,route+"/shared","GET",401)
            require(shared[0].exists(),"restricted read blocks existing copy without silent file mutation")
            docs,_ = request(base,ROUTE+"/documents",200,a)
            doc = next(d for d in docs["documents"] if d["purpose"]=="MaskedPhotoPublication")
            request(base,ROUTE+"/2/grant",200,a,{"expectedRevision":0,"documentVersion":doc["version"],
                "documentSha256":doc["sha256"],"confirmed":True})
            http(base,route+"/shared","GET",404,b)
            request(base,ROUTE+"/2/withdraw",200,a,{"expectedRevision":1})
            http(base,route+"/shared","GET",404,b)
            require(http(base,route+"/","GET",200,a).startswith(b"\xff\xd8"),
                    "owner original remains accessible")
            http(base,route+"/share/revoke","POST",404,b)
            http(base,route+"/share/revoke","POST",204,a)
            require(not shared[0].exists(),"owner revocation physically removes shared copy")
            require(len(calls)==1,"restricted reads, draft events and revoke made no model calls")
        with server(temp,db,secret,"Development","false","false",fake_model_origin=model) as base:
            http(base,route+"/shared","GET",404,b)
            http(base,route+"/","DELETE",204,a)
            require(not list((temp/"photos").glob("*.jpg")),"revoked share cannot reappear after restart; cleanup complete")
    print("PHASE 6.05C SHARED PHOTO BOUNDARY PASSED",flush=True)


if __name__=="__main__":
    main()
