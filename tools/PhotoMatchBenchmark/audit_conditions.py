#!/usr/bin/env python3
"""Local-only capture-condition and hard-negative coverage audit.

Uses a manually labelled dataset from Step 33.16 and an explicit local
capture-conditions.json sidecar. Does NOT upload photos, inspect live DBs,
identify objects, or change matching thresholds. Counts are descriptive only.
"""
import argparse
import json
import struct
import sys
from collections import Counter
from pathlib import Path

from prepare_dataset import DatasetError, SPLITS, LABEL, collect

MAX_JSON_BYTES = 2_000_000
ANGLE = frozenset({"front", "rear", "side", "top", "bottom", "three_quarter", "other"})
LIGHTING = frozenset({"daylight", "indoor", "dim", "mixed"})
BACKGROUND = frozenset({"plain", "cluttered", "outdoor", "other"})
SOF_MARKERS = frozenset({0xC0, 0xC1, 0xC2, 0xC3, 0xC5, 0xC6, 0xC7,
                         0xC9, 0xCA, 0xCB, 0xCD, 0xCE, 0xCF})


def load_json(path):
    if path.is_symlink() or not path.is_file():
        raise DatasetError("Missing or linked audit input.")
    length = path.stat().st_size
    if not 0 < length <= MAX_JSON_BYTES:
        raise DatasetError("Audit input is too large or empty.")
    with path.open("r", encoding="utf-8") as f:
        data = json.load(f)
    if not isinstance(data, dict):
        raise DatasetError("Expected JSON object.")
    return data


def photo_dimensions(path):
    """Best-effort image HEADER dimensions, not full decoding or blur detection."""
    with path.open("rb") as f:
        header = f.read(32)
        if header[:8] == b"\x89PNG\r\n\x1a\n" and header[12:16] == b"IHDR":
            w, h = struct.unpack(">II", header[16:24])
            return (w, h) if 0 < w <= 100000 and 0 < h <= 100000 else None
        if header[:3] == b"\xff\xd8\xff":
            f.seek(2)
            # Bounded by Step 33.16 file size checks.
            while f.tell() < 10_000_000:
                tag = f.read(1)
                if not tag:
                    break
                if tag != b"\xff":
                    continue
                marker = f.read(1)
                while marker == b"\xff":
                    marker = f.read(1)
                if not marker:
                    break
                m = marker[0]
                if m in (0xD8, 0xD9, 0x01) or 0xD0 <= m <= 0xD7:
                    continue
                length_bytes = f.read(2)
                if len(length_bytes) != 2:
                    break
                n = int.from_bytes(length_bytes, "big")
                if n < 2:
                    break
                if m in SOF_MARKERS:
                    block = f.read(5)
                    if len(block) != 5:
                        break
                    h, w = struct.unpack(">HH", block[1:5])
                    return (w, h) if w and h else None
                f.seek(n - 2, 1)
            return None
        if header[:4] == b"RIFF" and header[8:12] == b"WEBP":
            kind = header[12:16]
            if kind == b"VP8X":
                # 24-bit width-1, height-1 fields at file offsets 24:30.
                w = 1 + int.from_bytes(header[24:27], "little")
                h = 1 + int.from_bytes(header[27:30], "little")
                return (w, h)
            if kind == b"VP8L" and header[20:21] == b"\x2f":
                bits = int.from_bytes(header[21:25], "little")
                return ((bits & 0x3fff) + 1, ((bits >> 14) & 0x3fff) + 1)
            if kind == b"VP8 " and header[23:26] == b"\x9d\x01\x2a":
                w, h = struct.unpack("<HH", header[26:30])
                return (w & 0x3fff, h & 0x3fff)
        return None


def gather_inventory(root):
    objects, _ = collect(root)  # Re-checks real files, SHA, links, labels, signatures.
    images = {}
    object_labels = {}
    for split, categories in objects.items():
        for category, members in categories.items():
            for object_id, relative_images in members:
                if object_id in object_labels:
                    raise DatasetError("Duplicate physical-object label.")
                object_labels[object_id] = (split, category)
                for rel in relative_images:
                    images[rel] = (split, category, object_id)
    return images, object_labels


def inspect(root):
    images, object_labels = gather_inventory(root)
    manifest = load_json(root / "manifest.json")
    conditions = load_json(root / "capture-conditions.json")
    pairs = manifest.get("pairs")
    photos = conditions.get("photos")
    objects = conditions.get("objects")
    if not isinstance(pairs, list) or not 0 < len(pairs) <= 10000:
        raise DatasetError("Invalid labelled pairs.")
    if not isinstance(photos, list) or len(photos) != len(images):
        raise DatasetError("Every image needs exactly one condition record.")
    if not isinstance(objects, list) or len(objects) != len(object_labels):
        raise DatasetError("Every physical object needs one appearance label.")

    photo_tags = {}
    for p in photos:
        if not isinstance(p, dict) or set(p) != {
            "image", "session", "angle", "lighting", "background"
        }:
            raise DatasetError("Invalid photo condition schema.")
        rel = p["image"]
        if not isinstance(rel, str) or rel not in images or rel in photo_tags:
            raise DatasetError("Unknown or duplicate image annotation.")
        if not isinstance(p["session"], str) or not LABEL.fullmatch(p["session"]):
            raise DatasetError("Session must be a non-sensitive pseudonymous slug.")
        if (not isinstance(p["angle"], str) or p["angle"] not in ANGLE
                or not isinstance(p["lighting"], str) or p["lighting"] not in LIGHTING
                or not isinstance(p["background"], str) or p["background"] not in BACKGROUND):
            raise DatasetError("Unknown capture condition.")
        photo_tags[rel] = p
    if set(photo_tags) != set(images):
        raise DatasetError("Missing image annotations.")

    styles = {}
    for o in objects:
        if not isinstance(o, dict) or set(o) != {"objectId", "appearanceGroup"}:
            raise DatasetError("Invalid appearance group annotation.")
        oid = o["objectId"]
        group = o["appearanceGroup"]
        if not isinstance(oid, str) or oid not in object_labels or oid in styles:
            raise DatasetError("Unknown or duplicate physical object.")
        if not isinstance(group, str) or not LABEL.fullmatch(group):
            raise DatasetError("Appearance groups must be non-sensitive slugs.")
        styles[oid] = group
    if set(styles) != set(object_labels):
        raise DatasetError("Missing appearance group annotations.")

    pair_ids = set()
    photo_pair_keys = set()
    counters = {s: Counter() for s in SPLITS}
    for p in pairs:
        if not isinstance(p, dict) or set(p) != {
            "pairId", "split", "leftObjectId", "rightObjectId",
            "samePhysicalObject", "leftImage", "rightImage"
        }:
            raise DatasetError("Invalid pair schema.")
        pid, split = p["pairId"], p["split"]
        left, right = p["leftImage"], p["rightImage"]
        li, ri = p["leftObjectId"], p["rightObjectId"]
        truth = p["samePhysicalObject"]
        if (not isinstance(pid, str) or not 0 < len(pid) <= 100
                or pid in pair_ids or split not in SPLITS or
                not isinstance(left, str) or not isinstance(right, str) or
                left == right or left not in images or right not in images or
                not isinstance(li, str) or not isinstance(ri, str) or
                not isinstance(truth, bool) or truth != (li == ri)):
            raise DatasetError("Inconsistent pair identity.")
        pair_ids.add(pid)
        photo_pair = tuple(sorted((left, right)))
        if photo_pair in photo_pair_keys:
            raise DatasetError("Repeated or reversed pair of the same images.")
        photo_pair_keys.add(photo_pair)
        a, b = images[left], images[right]
        if a[0] != split or b[0] != split or a[2] != li or b[2] != ri:
            raise DatasetError("Pair does not match physical-object inventory.")
        if a[1] != b[1]:
            # This generator is deliberately same-type only.
            raise DatasetError("Cross-category pairs not supported in this protocol.")
        c = counters[split]
        x, y = photo_tags[left], photo_tags[right]
        if truth:
            c["positivePairs"] += 1
            if x["session"] == y["session"]:
                c["sameSessionPositivePairs"] += 1
            if x["angle"] != y["angle"]:
                c["differentAnglePositivePairs"] += 1
            if x["lighting"] != y["lighting"]:
                c["differentLightingPositivePairs"] += 1
            if x["background"] != y["background"]:
                c["differentBackgroundPositivePairs"] += 1
        else:
            c["negativePairs"] += 1
            if styles[li] == styles[ri]:
                c["hardNegativePairs"] += 1

    sessions = {s: set() for s in SPLITS}
    for rel, (_, _, _) in images.items():
        split = images[rel][0]
        sessions[split].add(photo_tags[rel]["session"])
    shared_sessions = len(sessions["development"] & sessions["holdout"])
    split_results = {}
    flags = []
    if shared_sessions:
        flags.append("shared_capture_sessions_across_splits")
    for split in SPLITS:
        image_paths = [p for p, (s, _, _) in images.items() if s == split]
        refs = [photo_tags[p] for p in image_paths]
        undersized, dimensions_unknown = 0, 0
        for p in image_paths:
            dims = photo_dimensions(root / p)
            if dims is None:
                dimensions_unknown += 1
            elif min(dims) < 256:
                undersized += 1
        c = counters[split]
        angle_count = len({p["angle"] for p in refs})
        lighting_count = len({p["lighting"] for p in refs})
        background_count = len({p["background"] for p in refs})
        count_objects = sum(1 for o in object_labels.values() if o[0] == split)
        ready = (count_objects >= 10 and c["positivePairs"] >= 20
                 and c["negativePairs"] >= 20)
        split_results[split] = {
            "objects": count_objects,
            "photos": len(refs),
            "positivePairs": c["positivePairs"],
            "negativePairs": c["negativePairs"],
            "hardNegativePairs": c["hardNegativePairs"],
            "sameSessionPositivePairs": c["sameSessionPositivePairs"],
            "differentAnglePositivePairs": c["differentAnglePositivePairs"],
            "differentLightingPositivePairs": c["differentLightingPositivePairs"],
            "differentBackgroundPositivePairs": c["differentBackgroundPositivePairs"],
            "captureSessions": len(sessions[split]),
            "angleTypes": angle_count,
            "lightingTypes": lighting_count,
            "backgroundTypes": background_count,
            "undersizedHeaderPhotos": undersized,
            "unknownHeaderDimensions": dimensions_unknown,
            "minimumPairCountMet": ready
        }
        if not ready:
            flags.append(split + "_insufficient_pair_counts")
        if c["hardNegativePairs"] == 0:
            flags.append(split + "_no_annotated_hard_negatives")
        if c["sameSessionPositivePairs"]:
            flags.append(split + "_same_session_positive_pairs")
        if c["differentAnglePositivePairs"] == 0 or angle_count < 2:
            flags.append(split + "_limited_angle_diversity")
        if c["differentLightingPositivePairs"] == 0 or lighting_count < 2:
            flags.append(split + "_limited_lighting_diversity")
        if background_count < 2:
            flags.append(split + "_limited_background_diversity")
        if undersized:
            flags.append(split + "_small_image_headers")
        if dimensions_unknown:
            flags.append(split + "_unreadable_image_headers")

    return {
        "protocol": "photo-capture-audit-v1",
        "status": "review_needed" if flags else "descriptive_checks_passed",
        "crossSplitCaptureSessions": shared_sessions,
        "splits": split_results,
        "flags": flags,
        "note": "Manual labels and capture-condition tags are not independently "
                "verified. Dimensions are read from file headers only; image "
                "focus, privacy, physical identity, FPR and calibration are "
                "NOT validated. No photos or identifiers were exported."
    }


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", required=True)
    parser.add_argument("--confirm-permissions", action="store_true")
    parser.add_argument("--dry-run", action="store_true")
    args = parser.parse_args(argv)
    if not args.confirm_permissions:
        raise DatasetError("Explicit permission and annotation review required.")
    root = Path(args.root).absolute()
    result = inspect(root)
    if not args.dry_run:
        out = root / "quality-audit.json"
        if out.is_symlink() or out.exists():
            raise DatasetError("Existing audit report will not be overwritten.")
        with out.open("x", encoding="utf-8") as f:
            json.dump(result, f, ensure_ascii=False, indent=2)
            f.write("\n")
    print(json.dumps(result, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    try:
        main()
    except (DatasetError, OSError, TypeError, ValueError, KeyError, UnicodeError):
        print("Photo quality audit stopped. Check approved local labels, "
              "manifest and capture conditions; no files were changed.",
              file=sys.stderr)
        sys.exit(1)
