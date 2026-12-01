"""Check the repository's 140-column policy.

The full audit scans every tracked source file. CI uses --changed so legacy line-length
debt does not prevent unrelated, correctly formatted changes from being merged.
"""
from __future__ import annotations

import argparse
import fnmatch
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
INCLUDE = ("*.cs", "*.py", "*.qml", "*.ps1")
EXCLUDE = (
    "src/terminal/clink/*",
    "*VsCodeTheme*",
    "*.g.cs",
    "*.Designer.cs",
    "*/obj/*",
    "*/bin/*",
)
HUNK = re.compile(r"^@@ -\\d+(?:,\\d+)? \\+(\\d+)(?:,(\\d+))? @@")


def git(*args: str) -> str:
    result = subprocess.run(
        ["git", *args],
        cwd=ROOT,
        check=True,
        capture_output=True,
        text=True,
        encoding="utf-8",
    )
    return result.stdout


def tracked_files() -> list[str]:
    return [path for path in git("ls-files", "-z").split("\\0") if path]


def in_scope(path: str) -> bool:
    return any(fnmatch.fnmatch(path, pattern) for pattern in INCLUDE) and not any(
        fnmatch.fnmatch(path, pattern) for pattern in EXCLUDE
    )


def full_audit(limit: int) -> list[tuple[str, int, int]]:
    violations: list[tuple[str, int, int]] = []
    for relative in tracked_files():
        path = ROOT / relative
        if not in_scope(relative) or not path.is_file():
            continue
        source = path.read_text(encoding="utf-8-sig", errors="replace")
        for number, line in enumerate(source.splitlines(), 1):
            if len(line) > limit:
                violations.append((relative, number, len(line)))
    return violations


def changed_audit(base: str, limit: int) -> list[tuple[str, int, int]]:
    """Check added lines in base...HEAD; unchanged legacy lines are reported by full_audit."""
    diff = git(
        "diff",
        "--no-ext-diff",
        "--no-renames",
        "--unified=0",
        f"{base}...HEAD",
        "--",
        "*.cs",
        "*.py",
        "*.qml",
        "*.ps1",
    )
    path = ""
    new_line = 0
    violations: list[tuple[str, int, int]] = []
    for entry in diff.splitlines():
        if entry.startswith("+++ b/"):
            path = entry[6:]
            continue
        if entry.startswith("+++ ") or entry.startswith("--- "):
            continue
        match = HUNK.match(entry)
        if match:
            new_line = int(match.group(1))
            continue
        if entry.startswith("+") and not entry.startswith("+++"):
            length = len(entry) - 1
            if path and in_scope(path) and length > limit:
                violations.append((path, new_line, length))
            new_line += 1
        elif entry.startswith(" "):
            new_line += 1
    return violations


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--max", type=int, default=140)
    parser.add_argument(
        "--changed",
        action="store_true",
        help="check only added lines between --base and HEAD",
    )
    parser.add_argument("--base", help="base commit for --changed (SHA or ref)")
    args = parser.parse_args()

    if args.changed and not args.base:
        parser.error("--base is required with --changed")

    try:
        violations = changed_audit(args.base, args.max) if args.changed else full_audit(args.max)
    except subprocess.CalledProcessError as error:
        print(error.stderr or str(error), file=sys.stderr)
        return 2

    for path, line, length in violations:
        print(f"{path}:{line}: {length} > {args.max}")
    mode = "added line(s)" if args.changed else "tracked line(s)"
    print(f"{len(violations)} violating {mode} over {args.max} columns.")
    return 1 if violations else 0


if __name__ == "__main__":
    raise SystemExit(main())
