#!/usr/bin/env python3
"""Repack edited Le Mans OBJ files into deterministic, ordinary-Git archives."""

import gzip
import hashlib
import json
from pathlib import Path
import shutil


def main():
    directory = Path(__file__).resolve().parent
    root = directory.parent.parent
    manifest_path = directory / "manifest.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    # Use the existing manifest so a missing/deleted model cannot be silently
    # omitted from the next commit. New models must be added explicitly.
    for entry in manifest["files"]:
        source = root / entry["path"]
        metadata = Path(str(source) + ".meta")
        if not source.is_file() or not metadata.is_file():
            raise FileNotFoundError(f"Restore geometry in Unity before repacking: {source}")
        with source.open("rb") as raw:
            if raw.read(42).startswith(b"version https://git-lfs.github.com/spec/"):
                raise ValueError(f"Cannot pack an LFS pointer instead of geometry: {source}")
    for entry in manifest["files"]:
        source = root / entry["path"]
        archive = directory / entry["archive"]
        temporary = archive.with_suffix(archive.suffix + ".tmp")
        try:
            with source.open("rb") as raw, temporary.open("wb") as packed:
                with gzip.GzipFile(filename="", fileobj=packed, mode="wb", compresslevel=6, mtime=0) as output:
                    shutil.copyfileobj(raw, output)
            if temporary.stat().st_size >= 100 * 1024 * 1024:
                raise ValueError(f"Archive exceeds GitHub's regular-file limit: {archive}")
            digest = hashlib.sha256()
            with source.open("rb") as raw:
                for chunk in iter(lambda: raw.read(1024 * 1024), b""):
                    digest.update(chunk)
            entry.update(size=source.stat().st_size, sha256=digest.hexdigest(),
                         compressed_size=temporary.stat().st_size,
                         metadata=Path(str(source) + ".meta").read_text(encoding="utf-8"))
            temporary.replace(archive)
        finally:
            temporary.unlink(missing_ok=True)
    manifest_path.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"Packed {len(manifest['files'])} Le Mans meshes. Commit the archives and manifest together.")


if __name__ == "__main__":
    main()
