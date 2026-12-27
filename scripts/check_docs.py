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


def validate(site):
    pages = {file: Page(file) for file in site.rglob("*.html")}
    errors = []
    for path, page in pages.items():
        if path.name == "versions.html":
            if not any("preview/index.html" in url for url in page.links):
                errors.append(f"No version navigation on {path}")
            if not json.loads((path.parent / "index.json").read_text(encoding="utf-8-sig")):
                errors.append(f"Empty search index at {path}")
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
