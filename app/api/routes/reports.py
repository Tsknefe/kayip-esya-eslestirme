from datetime import timezone

from fastapi import APIRouter, HTTPException, Query, status
from sqlalchemy import select

from app.api.deps import CurrentUser, DbSession
from app.models import Report
from app.schemas import ReportCreate, ReportOut, ReportStatusUpdate

router = APIRouter(prefix="/reports", tags=["Reports"])


@router.post("", response_model=ReportOut, status_code=status.HTTP_201_CREATED)
def create_report(payload: ReportCreate, db: DbSession, user: CurrentUser):
    values = payload.model_dump()
    values["occurred_at"] = values["occurred_at"].astimezone(timezone.utc)
    report = Report(owner_id=user.id, **values)
    db.add(report)
    db.commit()
    db.refresh(report)
    return report


@router.get("", response_model=list[ReportOut])
def list_my_reports(
    db: DbSession,
    user: CurrentUser,
    limit: int = Query(default=20, ge=1, le=100),
    offset: int = Query(default=0, ge=0),
):
    stmt = (
        select(Report)
        .where(Report.owner_id == user.id)
        .order_by(Report.created_at.desc(), Report.id.desc())
        .limit(limit)
        .offset(offset)
    )
    return db.scalars(stmt).all()


def get_owned_report(report_id: str, db: DbSession, user: CurrentUser) -> Report:
    report = db.get(Report, report_id)
    if report is None or report.owner_id != user.id:
        # Baskasinin raporunun varligina iliskin bilgi sizdirilmaz.
        raise HTTPException(status_code=404, detail="Kayit bulunamadi")
    return report


@router.get("/{report_id}", response_model=ReportOut)
def get_report(report_id: str, db: DbSession, user: CurrentUser):
    return get_owned_report(report_id, db, user)


@router.patch("/{report_id}/status", response_model=ReportOut)
def change_report_status(
    report_id: str, payload: ReportStatusUpdate, db: DbSession, user: CurrentUser
):
    report = get_owned_report(report_id, db, user)
    report.status = payload.status
    db.commit()
    db.refresh(report)
    return report
