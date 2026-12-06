"""Actual HTTP visual processing boundary with textured synthetic images."""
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
    with tempfile.TemporaryDirectory(prefix="ke-visual-boundary-") as folder, fake_model() as (model,calls):
        temp = Path(folder)
        db = temp / "test.db"
        secret = secrets.token_urlsafe(48)
        password = "synthetic-" + secrets.token_hex(16)
        with server(temp,db,secret,"Development","false","false",fake_model_origin=model) as base:
            registration,_ = request(base,"/api/v1/auth/registration-documents",200)
            a = register(base,"visual-a@example.test",password,registration)
            b = register(base,"visual-b@example.test",password,registration)
            data = {"category":"Çanta","title":"Mavi okul çantası","description":"İki fermuarlı mavi çanta",
                    "color":"Mavi","locationText":"Test kampüsü","occurredAt":datetime.now(timezone.utc).isoformat()}
            lost = http(base,"/api/v1/reports/","POST",201,a,dict(data,reportType="Lost"))
            found = http(base,"/api/v1/reports/","POST",201,b,dict(data,reportType="Found"))
            source = "/api/v1/reports/"+lost["id"]
            candidate = "/api/v1/reports/"+found["id"]
            for route, token in ((source,a),(candidate,b)):
                http(base,route+"/photo/","POST",201,token,upload="textured")
            http(base,source+"/photo/analyze","GET",200,a)
            similar = http(base,source+"/photo/similar","GET",200,a)
            require(any(x["reportId"]==found["id"] for x in similar["matches"]),
                    "legacy visual positive control compares two textured photos")
            hybrid = http(base,source+"/hybrid-matches","GET",200,a)
            require(len(hybrid)==1 and hybrid[0]["candidate"]["id"]==found["id"] and
                    hybrid[0]["photoUsed"] is True and hybrid[0]["imageScore"] is not None,
                    "legacy hybrid positive control uses photo evidence")
            explain = http(base,source+"/hybrid-match-explanation","GET",200,a)
            require(explain["photoComparisonUsed"] is True,"legacy explanation reports photo comparison")
        with server(temp,db,secret,"Development","true","true",fake_model_origin=model) as base:
            def check():
                for route,token in ((source,a),(candidate,b)):
                    http(base,route+"/photo/analyze","GET",403,token)
                    http(base,route+"/photo/similar","GET",403,token)
                    text = http(base,route+"/matches","GET",200,token)
                    hybrid = http(base,route+"/hybrid-matches","GET",200,token)
                    require(len(text)==len(hybrid)==1 and text[0]["candidate"]["id"]==hybrid[0]["candidate"]["id"]
                            and hybrid[0]["photoUsed"] is False and hybrid[0]["imageScore"] is None
                            and hybrid[0]["score"]==hybrid[0]["textScore"]
                            and abs(text[0]["score"]-hybrid[0]["score"])<0.00011,
                            "restricted hybrid uses text only, in both ownership directions")
                    explain = http(base,route+"/hybrid-match-explanation","GET",200,token)
                    require(explain["photoComparisonUsed"] is False,
                            "restricted explanation has no photo evidence")
            check()
            http(base,source+"/photo/analyze","GET",404,b)
            http(base,source+"/photo/similar","GET",404,b)
            http(base,source+"/hybrid-matches","GET",404,b)
            http(base,source+"/hybrid-match-explanation","GET",404,b)
            http(base,source+"/photo/similar","GET",401)
            docs,_ = request(base,ROUTE+"/documents",200,a)
            doc = next(d for d in docs["documents"] if d["purpose"]=="LocalPhotoAnalysis")
            for token in (a,b):
                request(base,ROUTE+"/1/grant",200,token,{"expectedRevision":0,"documentVersion":doc["version"],
                    "documentSha256":doc["sha256"],"confirmed":True})
            check()
            require(not calls,"draft grants did not enable visual or model processing")
            request(base,ROUTE+"/1/withdraw",200,a,{"expectedRevision":1})
            check()
            require(http(base,source+"/photo/thumbnail","GET",200,a).startswith(b"\xff\xd8"),
                    "owner thumbnail remains accessible")
            for route,token in ((source,a),(candidate,b)):
                http(base,route+"/photo/","DELETE",204,token)
            require(not list((temp/"photos").glob("*.jpg")),"synthetic photos removed")
    print("PHASE 6.05D VISUAL BOUNDARY PASSED",flush=True)


if __name__=="__main__":
    main()
