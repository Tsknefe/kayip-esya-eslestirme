from contextlib import asynccontextmanager

from fastapi import FastAPI

from app.api.routes import auth, matches, reports
from app.core.config import get_settings


@asynccontextmanager
async def lifespan(app: FastAPI):
    if len(get_settings().jwt_secret) < 32:
        raise RuntimeError(
            "JWT_SECRET tanimlanmamis veya 32 karakterden kisa. "
            "README'deki .env kurulumunu tamamlayin."
        )
    yield


app = FastAPI(
    title="Kayıp Eşya Eşleştirme API",
    description="Selçuk Üniversitesi Topluma Hizmet Uygulamaları MVP",
    version="0.1.0",
    lifespan=lifespan,
)
app.include_router(auth.router, prefix="/api/v1")
app.include_router(reports.router, prefix="/api/v1")
app.include_router(matches.router, prefix="/api/v1")


@app.get("/health", tags=["System"])
def health():
    return {"status": "ok", "service": "kayip-esya-api"}
