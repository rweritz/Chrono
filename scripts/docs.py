"""Build the complete GitHub Pages tree from the checkout and verified release tags."""
import argparse
import json
import re
import shutil
import subprocess
import tempfile
import zipfile
from pathlib import Path
from urllib.request import urlopen
from xml.etree import ElementTree

from check_docs import validate

ROOT = Path(__file__).resolve().parents[1]
DOCS = ROOT / "docs"
WORK = ROOT / ".docfx"
RELEASES = json.loads((DOCS / "releases.json").read_text())
STABLE = max(RELEASES, key=lambda v: tuple(map(int, v.split("."))), default=None)


def read(path):
    return path.read_text(encoding="utf-8-sig")


def write(path, text):
    path.write_text(text, encoding="utf-8")


def extract_release(root, version):
    tag = f"Aion-v{version}"
    revision = subprocess.check_output(["git", "rev-list", "-1", tag], cwd=ROOT, text=True).strip()
    if revision != RELEASES[version]:
        raise ValueError(f"Unexpected commit for {tag}")
    archive = root / "release.zip"
    subprocess.run(["git", "archive", "--format=zip", "-o", archive, tag, "src", "docs",
                    "Directory.Build.props", "Directory.Packages.props", "global.json", "README.md"],
                   cwd=ROOT, check=True)
    with zipfile.ZipFile(archive) as source:
        source.extractall(root)
    docs = root / "docs"
    if not (docs / "docfx.json").exists() or "unreleased APIs" in read(docs / "users/getting-started.md"):
        raise ValueError(f"{tag} needs a compatible release guide with pinned installation steps")


def add_video(docs):
    url = DOCS / "media/video.url"
    if not url.exists():
        return
    match = re.fullmatch(r"https://www.youtube.com/watch\?v=([\w-]{11})", read(url).strip(), re.ASCII)
    if not match:
        raise ValueError("Expected a YouTube watch URL")
    for name in ("poster.webp", "captions.vtt", "transcript.txt"):
        if not (docs / "media" / name).stat().st_size:
            raise ValueError(f"Empty video asset: {name}")
    if not read(docs / "media/captions.vtt").startswith("WEBVTT"):
        raise ValueError("Expected WebVTT captions")
    page = docs / "index.md"
    write(page, read(page).replace("<!-- demo -->", f"""
<div class="demo">
<button type="button" data-video="{match[1]}"><img src="media/poster.webp" alt=""><span>Play Aion demonstration</span></button>
<a href="{match[0]}">Watch on YouTube</a> · <a href="media/transcript.txt">Transcript</a> · <a href="media/captions.vtt">Captions</a>
</div>
"""))


def root_namespace(project):
    return ElementTree.parse(project).findtext(".//RootNamespace") or project.stem


def tutorials(root, projects):
    sample = root / "sample"
    sample.mkdir()
    refs = ""
    imports = "using NodaTime;\n"
    # The 0.1.0 tutorials use a project omitted from that release's DocFX metadata.
    if (root / "src/Aion.Testing/Aion.Testing.csproj").is_file() and not any(
            project.stem == "Aion.Testing" for project in projects):
        refs = '<ProjectReference Include="../src/Aion.Testing/Aion.Testing.csproj" />'
        imports += "using Aion.Testing;\n"
    for project in projects:
        subprocess.run(["dotnet", "build", project, "-c", "Release", "-clp:ErrorsOnly"], cwd=root, check=True)
        refs += f'<ProjectReference Include="../src/{project.relative_to(root / "src").as_posix()}" />'
    write(sample / "sample.csproj", f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType></PropertyGroup><ItemGroup>{refs}</ItemGroup></Project>""")
    docs = root / "docs"
    pages = [docs / "index.md", docs / "users/getting-started.md", docs / "users/aggregation.md"]
    pages.extend(project.parent / "README.md" for project in projects if project.stem != "Aion")
    pages.extend(docs / "users" / name for name in
                     ("arithmetic-operations.md", "time-series-types.md", "testing.md", "named.md"))
    generation = docs / "users/generation.md"
    if generation.exists():
        pages.append(generation)
    program = []
    declarations = []
    usings = set()
    for page in pages:
        blocks = re.findall(r"```csharp\n(.*?)```", read(page), re.S)
        if not blocks:
            raise ValueError(f"No example in {page}")
        codes = []
        for block in blocks:
            # Type declarations must follow all statements, and other namespaces apply to the whole program.
            match = re.search(r"^public (?:sealed |readonly |static )*(?:class|record|struct) ", block, re.M)
            if match:
                declarations.append(block[match.start():])
                block = block[:match.start()]
            usings.update(re.findall(r"^using (?!Aion\b|NodaTime;)[\w.]+;$", block, flags=re.M))
            codes.append(re.sub(r"^using [\w.]+;$", "", block, flags=re.M))
        # Some tutorials build on the preceding block. Aggregation examples stand alone.
        examples = codes if page.name == "aggregation.md" else ["\n".join(codes)]
        program.extend("{\n" + code + "\n}" for code in examples)
    imports += "".join(f"using {root_namespace(p)};\n" for p in projects)
    imports += "".join(f"{line}\n" for line in sorted(usings))
    write(sample / "Program.cs", imports + "\n".join(program + declarations))
    subprocess.run(["dotnet", "run", "-c", "Release"], cwd=sample, check=True)


def build(root, version, verify):
    docs = root / "docs"
    if version:
        extract_release(root, version)
    else:
        for folder in ("src", "docs"):
            shutil.copytree(ROOT / folder, root / folder, ignore=shutil.ignore_patterns("bin", "obj", "_site", "api"))
        for file in ("Directory.Build.props", "Directory.Packages.props", "global.json", "README.md"):
            shutil.copyfile(ROOT / file, root / file)
    sources = json.loads(read(docs / "docfx.json"))["metadata"][0]["src"][0]
    projects = [(docs / sources["src"] / path).resolve() for path in sources["files"]]
    if version:
        for project in projects:
            if ElementTree.parse(project).findtext(".//Version") != version:
                raise ValueError(f"Version mismatch in {project}")
            if verify:
                package = project.stem.lower()
                with urlopen(f"https://api.nuget.org/v3-flatcontainer/{package}/index.json", timeout=30) as response:
                    if version not in json.load(response)["versions"]:
                        raise ValueError(f"{project.stem} {version} is unavailable on NuGet")
    tutorials(root, projects)
    add_video(docs)
    config = json.loads(read(docs / "docfx.json"))
    label = "Unreleased" if not version else f"{version} stable" if version == STABLE else f"{version} archive"
    config["build"]["globalMetadata"]["_appName"] = f"{config['build']['globalMetadata']['_appTitle']} · {label}"
    write(docs / "docfx.json", json.dumps(config))
    # Cross-version destinations are outside each DocFX project. Validate after assembly.
    write(docs / "versions.md", "# Documentation versions\n\n<!-- versions -->\n")
    subprocess.run(["dotnet", "docfx", docs / "docfx.json", "--warningsAsErrors"], cwd=ROOT, check=True)
    site = docs / "_site"
    (site / "manifest.json").unlink(missing_ok=True)
    for project in projects:
        if not (site / "api" / (root_namespace(project) + ".html")).exists():
            raise ValueError(f"Missing API for {project.stem}")
    return site


def navigation(site, prefix, label):
    page = site / "versions.html"
    links = {"index.html": f"Stable {STABLE}" if STABLE else "Aion home", "preview/index.html": "Preview (unreleased)"}
    links.update({f"versions/{v}/index.html": f"Aion {v}" for v in RELEASES})
    menu = "".join(f'<li><a href="{prefix}{path}">{name}</a></li>' for path, name in links.items())
    write(page, read(page).replace("<!-- versions -->", f"<p>Reading {label}</p><ul>{menu}</ul>"))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--verify-packages", action="store_true", help="Check tagged versions on NuGet")
    args = parser.parse_args()
    WORK.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=WORK) as tmp:
        stage = Path(tmp)
        site = stage / "Aion"
        for version in [None, *RELEASES]:
            root = stage / (version or "main")
            root.mkdir()
            result = build(root, version, args.verify_packages)
            if version == STABLE:
                shutil.copytree(result, site, dirs_exist_ok=True)
                navigation(site, "", f"stable {version}" if version else "preview")
            target = site / "versions" / version if version else site / "preview"
            shutil.copytree(result, target)
            navigation(target, "../../" if version else "../", version or "preview")
        validate(site, RELEASES)
        output = WORK / "Aion"
        if output.exists():
            shutil.rmtree(output)
        site.rename(output)


if __name__ == "__main__":
    main()
