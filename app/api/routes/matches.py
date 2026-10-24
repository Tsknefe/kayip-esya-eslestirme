from fastapi import APIRouter, HTTPException, Query
from sqlalchemy import select

from app.api.deps import CurrentUser, DbSession
from app.models import Report, ReportStatus, ReportType
from app.schemas import MatchOut, MatchPreview
from app.services.matching import normalize, similarity

router = APIRouter(prefix="/reports", tags=["Matches"])


@router.get("/{report_id}/matches", response_model=list[MatchOut])
def find_matches(
    report_id: str,
    db: DbSession,
    user: CurrentUser,
    min_score: float = Query(default=0.45, ge=0.45, le=1),
    limit: int = Query(default=10, ge=1, le=50),
):
    source = db.get(Report, report_id)
    if source is None or source.owner_id != user.id:
        raise HTTPException(status_code=404, detail="Kayit bulunamadi")
    if source.status != ReportStatus.ACTIVE:
        return []
    other_type = ReportType.FOUND if source.report_type == ReportType.LOST else ReportType.LOST
    candidates = db.scalars(
        select(Report)
        .where(
            Report.report_type == other_type,
            Report.status == ReportStatus.ACTIVE,
            Report.owner_id != user.id,
        )
        .order_by(Report.created_at.desc())
        .limit(500)
    ).all()
    matches = []
    for candidate in candidates:
        if normalize(source.category) != normalize(candidate.category):
            continue
        score = similarity(source, candidate)
        if score >= min_score:
            matches.append(
                MatchOut(
                    score=score,
                    candidate=MatchPreview.model_validate(candidate, from_attributes=True),
                )
            )
    return sorted(matches, key=lambda result: result.score, reverse=True)[:limit]
