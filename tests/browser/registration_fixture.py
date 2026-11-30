"""Current legal-document evidence for synthetic accounts on a disposable API."""

import re


def registration_evidence(call):
    documents = call("/api/v1/auth/registration-documents")
    if documents.get("isDraft") is not True:
        raise AssertionError("Expected draft registration documents from the isolated API")
    for key in ("privacyNotice", "terms"):
        document = documents[key]
        if not document["version"] or not document["text"] or not re.fullmatch(r"[a-f0-9]{64}", document["sha256"]):
            raise AssertionError("Invalid draft registration document")
    return {
        "privacyAcknowledged": True,
        "termsAccepted": True,
        "privacyNoticeVersion": documents["privacyNotice"]["version"],
        "privacyNoticeSha256": documents["privacyNotice"]["sha256"],
        "termsVersion": documents["terms"]["version"],
        "termsSha256": documents["terms"]["sha256"],
    }
