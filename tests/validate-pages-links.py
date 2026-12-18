#!/usr/bin/env python3
"""Validate local routes and anchors in the final ServerApp Pages tree."""
from __future__ import annotations

import sys
from html.parser import HTMLParser
from pathlib import Path
from urllib.parse import unquote, urlsplit


class PageParser(HTMLParser):
    def __init__(self) -> None:
        super().__init__(convert_charrefs=True)
        self.ids: set[str] = set()
        self.references: list[tuple[str, str]] = []

    def handle_starttag(self, tag: str, attrs: list[tuple[str, str | None]]) -> None:
        values = dict(attrs)
        if values.get("id"):
            self.ids.add(values["id"] or "")
        if tag == "a" and values.get("name"):
            self.ids.add(values["name"] or "")
        for attribute in ("href", "src", "poster"):
            value = values.get(attribute)
            if value:
                self.references.append((attribute, value))


def read_page(path: Path) -> PageParser:
    parser = PageParser()
    parser.feed(path.read_text(encoding="utf-8"))
    parser.close()
    return parser


def main() -> int:
    root = Path(sys.argv[1] if len(sys.argv) > 1 else "site").resolve()
    if not root.is_dir():
        print(f"Pages root does not exist: {root}", file=sys.stderr)
        return 2

    pages = sorted(root.rglob("*.html"))
    parsed = {page: read_page(page) for page in pages}
    errors: list[str] = []

    for source, parser in parsed.items():
        for attribute, reference in parser.references:
            parts = urlsplit(reference.strip())
            if parts.scheme or parts.netloc or (not parts.path and not parts.fragment):
                continue
            raw_path = unquote(parts.path)
            target = (root / raw_path.lstrip("/")) if raw_path.startswith("/") else (
                source.parent / raw_path if raw_path else source
            )
            target = target.resolve()
            if not target.is_relative_to(root):
                errors.append(f"{source.relative_to(root)}: route escapes site root: {reference}")
                continue
            if target.is_dir():
                target = target / "index.html"
            elif not target.exists() and not target.suffix:
                candidate = target / "index.html"
                if candidate.is_file():
                    target = candidate
            if not target.is_file():
                errors.append(f"{source.relative_to(root)}: missing local {attribute}: {reference}")
                continue
            if parts.fragment and target.suffix.lower() in {".html", ".htm"}:
                target_parser = parsed.get(target)
                if target_parser is None:
                    target_parser = read_page(target)
                    parsed[target] = target_parser
                fragment = unquote(parts.fragment)
                if fragment not in target_parser.ids:
                    errors.append(
                        f"{source.relative_to(root)}: missing #{fragment} in "
                        f"{target.relative_to(root)} (from {reference})"
                    )

    if errors:
        print("ServerApp Pages route validation failed:")
        for error in errors:
            print(f" - {error}")
        return 1
    print(f"Validated {len(pages)} HTML pages and all local routes and anchors.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
