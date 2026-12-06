#!/usr/bin/env python3
"""本家Meltype (yksr-melt/Meltype) の指定タグと、ローカルの dictionaries/ および
src/Meltype.Core/ の差分を報告する (既定では何も書き換えない)。

使い方:
    python sync_upstream_check.py v1.8.0            # 差分報告のみ
    python sync_upstream_check.py v1.8.0 --apply-dictionaries
                                                    # dictionaries/ のデータを本家版で置き換える

比較は GitHub API の tree (blob SHA) とローカルファイルの git blob SHA で行う。
--apply-dictionaries を付けた場合も、src/Meltype.Core のコードは書き換えない
(Android 固有の変更が混ざるため、コードの統合は手作業で行う。手順は docs/UPSTREAM_SYNC.md)。
"""
import hashlib
import json
import sys
import urllib.request
from pathlib import Path

REPO = "yksr-melt/Meltype"
ROOT = Path(__file__).resolve().parents[2]
TARGET_DIRS = ("dictionaries/", "src/Meltype.Core/")


def git_blob_sha(data: bytes) -> str:
    return hashlib.sha1(b"blob " + str(len(data)).encode() + b"\0" + data).hexdigest()


def fetch_tree(tag: str) -> dict:
    url = f"https://api.github.com/repos/{REPO}/git/trees/{tag}?recursive=1"
    req = urllib.request.Request(url, headers={"User-Agent": "Meltype-Android-sync-check", "Accept": "application/vnd.github+json"})
    with urllib.request.urlopen(req, timeout=300) as r:
        data = json.loads(r.read().decode("utf-8"))
    return {e["path"]: e["sha"] for e in data.get("tree", []) if e.get("type") == "blob"}


def fetch_blob(tag: str, path: str) -> bytes:
    # Raw media type でそのファイルの中身を取得する。
    url = f"https://raw.githubusercontent.com/{REPO}/{tag}/{path}"
    req = urllib.request.Request(url, headers={"User-Agent": "Meltype-Android-sync-check"})
    with urllib.request.urlopen(req, timeout=300) as r:
        return r.read()


def main() -> int:
    if len(sys.argv) < 2:
        print("usage: python sync_upstream_check.py <tag> [--apply-dictionaries]")
        return 2
    tag = sys.argv[1]
    apply_dict = "--apply-dictionaries" in sys.argv[2:]

    upstream = {p: s for p, s in fetch_tree(tag).items() if p.startswith(TARGET_DIRS)}
    local: dict[str, str] = {}
    for d in TARGET_DIRS:
        for f in (ROOT / d).rglob("*"):
            if f.is_file() and "bin" not in f.parts and "obj" not in f.parts:
                local[f.relative_to(ROOT).as_posix()] = git_blob_sha(f.read_bytes())

    changed = sorted(p for p in upstream.keys() & local.keys() if upstream[p] != local[p])
    added_new = sorted(upstream.keys() - local.keys())          # 本家にあってローカルに無い
    only_local = sorted(local.keys() - upstream.keys())          # ローカルにあって本家に無い (Android固有)

    print(f"tag: {tag}")
    print(f"upstream files: {len(upstream)}, local files: {len(local)}")
    print(f"changed: {len(changed)}, upstream-only: {len(added_new)}, local-only: {len(only_local)}")
    for title, items in (("CHANGED", changed), ("UPSTREAM ONLY", added_new), ("LOCAL ONLY", only_local)):
        if items:
            print(f"--- {title} ---")
            for p in items:
                print(p)

    if apply_dict:
        targets = [p for p in changed + added_new if p.startswith("dictionaries/")]
        for p in targets:
            dest = ROOT / p
            dest.parent.mkdir(parents=True, exist_ok=True)
            dest.write_bytes(fetch_blob(tag, p))
            print("applied:", p)
        if not targets:
            print("dictionaries: no differences to apply")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
