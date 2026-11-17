#!/usr/bin/env python3
"""Create an explicit, local-only labelled photo-pair manifest.

No network, production API, database, EXIF processing, or automatic consent
inference. The operator must manually label physical objects and confirm that
every image is authorized, privacy-reviewed, and separately captured.

Folder convention:
  ROOT/development/headphones/item-01/view-01.jpg
  ROOT/development/headphones/item-01/view-02.jpg
  ROOT/development/headphones/item-01/view-03.jpg
  ROOT/development/headphones/item-02/...
  ROOT/holdout/headphones/other-item-01/...

The generated manifest stays in ROOT/manifest.json; the app never receives it.
"""
import argparse
import hashlib
import json
import re
import sys
from pathlib import Path

SPLITS = ("development", "holdout")
EXTENSIONS = {".jpg", ".jpeg", ".png", ".webp"}
MAX_SIZE = 10_000_000
MAX_IMAGES = 1000
MAX_PAIRS = 10000
LABEL = re.compile(r"^[a-z][a-z0-9_-]{1,39}$")


class DatasetError(Exception):
    pass


def _image_signature(path: Path, head: bytes) -> bool:
    suffix = path.suffix.lower()
    if suffix == ".png":
        return head.startswith(b"\x89PNG\r\n\x1a\n")
    if suffix in (".jpg", ".jpeg"):
        return head.startswith(b"\xff\xd8\xff")
    if suffix == ".webp":
        return head.startswith(b"RIFF") and head[8:12] == b"WEBP"
    return False


def _no_link(path: Path):
    if path.is_symlink():
        raise DatasetError("Linked files and directories are not allowed.")


def _photo(path: Path, seen_hashes: set[str]) -> str:
    _no_link(path)
    if not path.is_file() or path.suffix.lower() not in EXTENSIONS:
        raise DatasetError("Only regular JPG, PNG and WEBP image files are allowed.")
    if path.stat().st_size < 128 or path.stat().st_size > MAX_SIZE:
        raise DatasetError("Image size is outside the allowed range.")
    with path.open("rb") as stream:
        start = stream.read(131072)
        if not _image_signature(path, start):
            raise DatasetError("Image file signature does not match extension.")
        # Metadata removal must be performed BEFORE adding photos to dataset.
        # This is a guard for known EXIF chunks, not a comprehensive privacy scan.
        if b"Exif\x00\x00" in start or b"eXIf" in start:
            raise DatasetError("EXIF metadata detected; remove it before using photos.")
        stream.seek(0)
        hasher = hashlib.sha256()
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            hasher.update(block)
        digest = hasher.hexdigest()
    if digest in seen_hashes:
        raise DatasetError("Repeated photo bytes found; take a distinct photograph.")
    seen_hashes.add(digest)
    return path.name


def collect(root: Path):
    _no_link(root)
    if not root.is_dir():
        raise DatasetError("Dataset directory does not exist.")
    objects: dict[str, dict[str, list[tuple[str, list[str]]]]] = {}
    seen_object_ids: dict[str, str] = {}
    seen_hashes: set[str] = set()
    count_images = 0
    for split in SPLITS:
        split_root = root / split
        _no_link(split_root)
        if not split_root.is_dir():
            raise DatasetError("Both development and holdout directories are required.")
        categories: dict[str, list[tuple[str, list[str]]]] = {}
        for category in sorted(split_root.iterdir()):
            _no_link(category)
            if not category.is_dir() or not LABEL.fullmatch(category.name):
                raise DatasetError("Invalid type label; use lowercase ASCII folder names.")
            items: list[tuple[str, list[str]]] = []
            for item in sorted(category.iterdir()):
                _no_link(item)
                if not item.is_dir() or not LABEL.fullmatch(item.name):
                    raise DatasetError("Invalid physical object identifier.")
                if item.name in seen_object_ids:
                    raise DatasetError("Physical object ID repeated across dataset.")
                seen_object_ids[item.name] = split
                images = []
                for photo in sorted(item.iterdir()):
                    _photo(photo, seen_hashes)
                    count_images += 1
                    if count_images > MAX_IMAGES:
                        raise DatasetError("Too many photos in one dataset.")
                    images.append(photo.relative_to(root).as_posix())
                if len(images) < 2:
                    raise DatasetError("At least two separate photos per physical object are required.")
                items.append((item.name, images))
            if items:
                categories[category.name] = items
        objects[split] = categories
    return objects, count_images


def build_pairs(objects: dict):
    pairs = []
    counts = {}
    for split in SPLITS:
        positives, negatives = 0, 0
        for category, items in objects[split].items():
            # Use two adjacent independent views per object where available.
            # This is still not statistically independent when images are reused.
            for object_id, images in items:
                for index in range(min(len(images) - 1, 2)):
                    pairs.append({
                        "pairId": f"{split[:3]}-positive-{positives + 1:04d}",
                        "split": split,
                        "leftObjectId": object_id,
                        "rightObjectId": object_id,
                        "samePhysicalObject": True,
                        "leftImage": images[index],
                        "rightImage": images[index + 1],
                    })
                    positives += 1

            # Hard negatives: same category, distinct physical objects.
            # Deterministic ring neighbours avoid quadratic pair expansion.
            n = len(items)
            edges = set()
            for i in range(n):
                for offset in (1, 2):
                    j = (i + offset) % n
                    if i == j:
                        continue
                    edge = tuple(sorted((i, j)))
                    if edge in edges:
                        continue
                    edges.add(edge)
                    left, right = items[edge[0]], items[edge[1]]
                    pairs.append({
                        "pairId": f"{split[:3]}-negative-{negatives + 1:04d}",
                        "split": split,
                        "leftObjectId": left[0],
                        "rightObjectId": right[0],
                        "samePhysicalObject": False,
                        "leftImage": left[1][0],
                        "rightImage": right[1][0],
                    })
                    negatives += 1
        counts[split] = {
            "objects": sum(len(items) for items in objects[split].values()),
            "positivePairs": positives,
            "negativePairs": negatives,
            "minimumGateMet": positives >= 20 and negatives >= 20 and
                              sum(len(items) for items in objects[split].values()) >= 10,
        }
    if len(pairs) > MAX_PAIRS:
        raise DatasetError("Generated pair manifest is too large.")
    return pairs, counts


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", required=True,
                        help="Only this exact, manually prepared local dataset.")
    parser.add_argument("--confirm-permissions", action="store_true",
                        help="Confirm manual physical-object labels, permissions and privacy review.")
    parser.add_argument("--dry-run", action="store_true",
                        help="Show aggregate counts without writing any file.")
    args = parser.parse_args(argv)
    if not args.confirm_permissions:
        raise DatasetError("First review the photos and explicitly confirm permissions.")
    root = Path(args.root).absolute()
    objects, images = collect(root)
    pairs, counts = build_pairs(objects)
    if not pairs:
        raise DatasetError("Not enough labelled image pairs for evaluation.")

    output = root / "manifest.json"
    if not args.dry_run:
        if output.exists() or output.is_symlink():
            raise DatasetError("manifest.json already exists; it will not be overwritten.")
        # x = exclusive creation; no overwriting personal files.
        with output.open("x", encoding="utf-8") as stream:
            json.dump({"pairs": pairs}, stream, ensure_ascii=False, indent=2)
            stream.write("\n")

    print(json.dumps({
        "imageCount": images, "pairCount": len(pairs),
        "splits": counts,
        "readyForExploration": all(x["minimumGateMet"] for x in counts.values()),
        "manifestCreated": not args.dry_run,
        "status": "exploratory_only" if all(x["minimumGateMet"] for x in counts.values())
                  else "insufficient_labelled_photos",
        "warning": "Folders are human labels, not validated physical identity. "
                   "No performance/ownership claims; photos were not uploaded."
    }, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    try:
        main()
    except (DatasetError, OSError, ValueError) as exc:
        # Don't disclose filesystem paths or subject names in logs.
        print("Dataset preparation stopped: dataset checks failed. "
              "Verify permission, labels, file format and unique photos.",
              file=sys.stderr)
        sys.exit(1)
