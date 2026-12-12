"""Synthetic image + disposable loopback fake model; never uses a real Ollama instance."""
import contextlib
from datetime import datetime, timezone
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
from pathlib import Path
import runpy
import secrets
import struct
import tempfile
import threading
import urllib.error
import urllib.request
import zlib

helper = runpy.run_path(str(Path(__file__).with_name("Run-PrivacyConsentReadSmoke.py")))
server, request, register, require = (helper[k] for k in ("server","request","register","require"))
ROUTE = helper["ROUTE"]
opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))


def png(textured=False):
    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data))
    pixels = b"".join(b"\0" + (b"".join(
        bytes([20,30,40] if (x//4+y//4)%2 else [220,230,240]) for x in range(32))
        if textured else bytes([30,70,140])*32) for y in range(32))
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR",struct.pack(">IIBBBBB",32,32,8,2,0,0,0))
            + chunk(b"IDAT",zlib.compress(pixels)) + chunk(b"IEND",b""))


def http(base, route, method, expected, token=None, payload=None, upload=False):
    headers = {"Authorization":"Bearer "+token} if token else {}
    data = None
    if upload:
        boundary = "synthetic-" + secrets.token_hex(12)
        headers["Content-Type"] = "multipart/form-data; boundary="+boundary
        data = (("--"+boundary+'\r\nContent-Disposition: form-data; name="file"; filename="synthetic.png"\r\n'
                 +"Content-Type: image/png\r\n\r\n").encode() + png(textured=(upload == "textured")) + ("\r\n--"+boundary+"--\r\n").encode())
    elif payload is not None:
        headers["Content-Type"] = "application/json"
        data = json.dumps(payload).encode()
    req = urllib.request.Request(base+route,data=data,headers=headers,method=method)
    try:
        response = opener.open(req, timeout=15)
    except urllib.error.HTTPError as e:
        response = e
    with response:
        if response.code != expected:
            raise RuntimeError(f"{method} {route}: expected {expected}, got {response.code}")
        raw = response.read()
        if raw and "json" in response.headers.get("Content-Type",""):
            return json.loads(raw)
        return raw


@contextlib.contextmanager
def fake_model(privacy_scan=False):
    calls = []
    class Handler(BaseHTTPRequestHandler):
        def log_message(self,*args):
            pass
        def do_POST(self):
            # HttpClient JsonContent may use HTTP/1.1 chunked transfer.
            if self.headers.get("Transfer-Encoding", "").lower() == "chunked":
                parts = []
                total = 0
                while True:
                    size = int(self.rfile.readline(128).split(b";", 1)[0].strip(), 16)
                    if size == 0:
                        while self.rfile.readline(8192) not in (b"\r\n", b""):
                            pass
                        break
                    total += size
                    if total > 2_000_000:
                        raise ValueError("Unexpected fake model request size")
                    parts.append(self.rfile.read(size))
                    if self.rfile.read(2) != b"\r\n":
                        raise ValueError("Invalid chunk")
                raw = b"".join(parts)
            else:
                size = int(self.headers["Content-Length"])
                if not 0 < size <= 2_000_000:
                    raise ValueError("Unexpected fake model request size")
                raw = self.rfile.read(size)
            body = json.loads(raw)
            calls.append((self.path, any(m.get("images") for m in body["messages"])))
            content = (dict.fromkeys(("identityDocument","studentCard","personFace","qrCode",
                                      "barcode","personalText","paymentCard","licensePlate"), False)
                       if privacy_scan else {"category":"Çanta","color":"Mavi","brand":None})
            reply = json.dumps({"message":{"content":json.dumps(content)}}).encode()
            self.send_response(200)
            self.send_header("Content-Type","application/json")
            self.send_header("Content-Length",str(len(reply)))
            self.end_headers()
            self.wfile.write(reply)
    with ThreadingHTTPServer(("127.0.0.1",0),Handler) as web:
        thread = threading.Thread(target=web.serve_forever,daemon=True)
        thread.start()
        try:
            yield f"http://127.0.0.1:{web.server_port}/", calls
        finally:
            web.shutdown()
            thread.join(timeout=5)


def main():
    with tempfile.TemporaryDirectory(prefix="ke-photo-boundary-") as folder, fake_model() as (model,calls):
        temp = Path(folder)
        db = temp / "test.db"
        secret = secrets.token_urlsafe(48)
        password = "synthetic-"+secrets.token_hex(16)
        with server(temp,db,secret,"Development","true","true",fake_model_origin=model) as base:
            registration,_ = request(base,"/api/v1/auth/registration-documents",200)
            a = register(base,"photo-a@example.test",password,registration)
            b = register(base,"photo-b@example.test",password,registration)
            report = http(base,"/api/v1/reports/","POST",201,a,{
                "reportType":"Lost","category":"Çanta","title":"Mavi test çantası",
                "description":"Sentetik test ilanı","locationText":"Test kampüsü",
                "occurredAt":datetime.now(timezone.utc).isoformat()})
            route = "/api/v1/reports/"+report["id"]+"/photo"
            region = {"x":0.1,"y":0.1,"width":0.5,"height":0.5}
            http(base,route+"/recognize","POST",403,a)
            require(not calls,"no model call before consent")
            docs,_ = request(base,ROUTE+"/documents",200,a)
            for purpose,key in ((1,"LocalPhotoAnalysis"),(2,"MaskedPhotoPublication")):
                d = next(d for d in docs["documents"] if d["purpose"]==key)
                request(base,ROUTE+f"/{purpose}/grant",200,a,{
                    "expectedRevision":0,"documentVersion":d["version"],
                    "documentSha256":d["sha256"],"confirmed":True})
            upload = http(base,route+"/?autoRecognize=true","POST",201,a,upload=True)
            require(upload["aiStatus"]=="disabled" and upload["aiSuggestion"] is None,
                    "private upload succeeds without AI even after draft grant")
            require(http(base,route+"/thumbnail","GET",200,a).startswith(b"\xff\xd8"),
                    "owner thumbnail remains accessible")
            http(base,route+"/","GET",404,b)
            http(base,route+"/recognize","POST",404,b)
            http(base,route+"/recognize","POST",401)
            http(base,route+"/recognize","POST",403,a)
            http(base,route+"/brand-focus","POST",403,a,region)
            http(base,route+"/privacy-check","POST",403,a)
            http(base,route+"/share/prepare","POST",200,a,{"rectangles":[]})
            http(base,route+"/share/publish","POST",403,a,{"confirmManualReview":True})
            http(base,route+"/shared","GET",404,b)
            require(not calls,"all restricted AI routes made zero model requests after draft grant")
            request(base,ROUTE+"/1/withdraw",200,a,{"expectedRevision":1})
            http(base,route+"/brand-focus","POST",403,a,region)
            http(base,route+"/share/revoke","POST",204,a)
            require(not calls,"withdrawal and revocation made zero model requests")
        # Positive control: same synthetic photo with the explicitly legacy preview flags.
        with server(temp,db,secret,"Development","false","false",fake_model_origin=model) as base:
            result = http(base,route+"/recognize","POST",200,a)
            require(result["category"]=="Çanta" and calls==[("/api/chat",True)],
                    "legacy positive control reached only the fake model")
            http(base,route+"/","DELETE",204,a)
            http(base,route+"/","GET",404,a)
            require(not list((temp/"photos").glob("*.jpg")),"owner deletion removed original and derivatives")
    print("PHASE 6.05B ISOLATED PHOTO HTTP BOUNDARY PASSED",flush=True)


if __name__=="__main__":
    main()
