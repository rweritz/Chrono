"""Validate generated links, anchors, assets and navigation across versions."""
import json
from html.parser import HTMLParser
from urllib.parse import unquote, urlsplit


class Page(HTMLParser):
    def __init__(self, path):
        super().__init__()
        self.links = []
        self.ids = set()
        self.feed(path.read_text(encoding="utf-8"))

    def handle_starttag(self, tag, attrs):
        for name, value in attrs:
            if name in ("href", "src") and value:
                self.links.append(value)
            if name == "id":
                self.ids.add(value)


def validate(site, releases):
    site = site.resolve()
    pages = {file: Page(file) for file in site.rglob("*.html")}
    errors = []
    roots = [site, site / "preview", *(site / "versions" / version for version in releases)]
    destinations = {root / "index.html" for root in roots}
    for root in roots:
        menu = root / "versions.html"
        if menu not in pages:
            errors.append(f"Missing version navigation at {menu}")
            continue
        links = {
            (root / unquote(target.path)).resolve()
            for url in pages[menu].links
            if not (target := urlsplit(url)).scheme and not target.netloc
        }
        for missing in destinations - links:
            errors.append(f"{menu.relative_to(site)} lacks a link to {missing.relative_to(site)}")
        if not json.loads((root / "index.json").read_text(encoding="utf-8-sig")):
            errors.append(f"Empty search index at {root}")

    for path, page in pages.items():
        for url in page.links:
            target = urlsplit(url)
            if target.scheme in ("https", "http", "mailto", "data") or target.netloc:
                continue
            file = (path.parent / unquote(target.path)).resolve() if target.path else path
            anchor = unquote(target.fragment)
            if (target.scheme or not file.is_relative_to(site) or not file.is_file()
                    or (anchor and file in pages and anchor not in pages[file].ids)):
                errors.append(f"{path.relative_to(site)} -> {url}")
    if errors:
        raise ValueError("\n".join(errors))
    print(f"Checked links on {len(pages)} pages.")
