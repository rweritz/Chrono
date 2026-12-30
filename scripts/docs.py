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


def release_key(key):
    return key.startswith("aion-"), tuple(map(int, key.removeprefix("aion-").split(".")))


def release_label(key):
    return "Aion " + key[5:] if key.startswith("aion-") else "Chrono " + key


STABLE = max(RELEASES, key=release_key)
GITHUB = "https://github.com/rweritz/Aion"


def read(path):
    return path.read_text(encoding="utf-8-sig")


def write(path, text):
    path.write_text(text, encoding="utf-8")


def extract_release(root, key):
    version = key.removeprefix("aion-")
    package = "Aion" if key.startswith("aion-") else "Chrono.TimeSeries"
    tag = f"{package}-v{version}"
    revision = subprocess.check_output(["git", "rev-list", "-1", tag], cwd=ROOT, text=True).strip()
    if revision != RELEASES[key]:
        raise ValueError(f"Unexpected commit for {tag}")
    archive = root / "release.zip"
    subprocess.run(["git", "archive", "--format=zip", "-o", archive, tag, "src", "docs",
                    "Directory.Build.props", "Directory.Packages.props", "global.json", "README.md"],
                   cwd=ROOT, check=True)
    with zipfile.ZipFile(archive) as source:
        source.extractall(root)
    docs = root / "docs"
    if package == "Chrono.TimeSeries":
        legacy_site(docs, tag, version)
    elif not (docs / "docfx.json").exists() or "unreleased APIs" in read(docs / "users/getting-started.md"):
        raise ValueError(f"{tag} needs a compatible release guide with pinned installation steps")


def legacy_site(docs, tag, version):
    """Adapt only the layout and install steps of the two pre-DocFX tags."""
    users = docs / "users"
    if not users.exists():
        users.mkdir()
        for guide in docs.glob("*.md"):
            guide.rename(users / guide.name)
    config = json.loads(read(DOCS / "docfx.json"))
    metadata = config["build"]["globalMetadata"]
    for key in ("_appTitle", "_appName", "_appFooter"):
        metadata[key] = metadata[key].replace("Aion", "Chrono", 1)
    config["metadata"][0]["src"][0]["files"] = ["Chrono.TimeSeries/Chrono.TimeSeries.csproj"]
    write(docs / "docfx.json", json.dumps(config))
    for folder in ("templates", "media"):
        shutil.copytree(DOCS / folder, docs / folder)
    shutil.copyfile(DOCS / "toc.yml", docs / "toc.yml")
    toc = read(DOCS / "users/toc.yml")
    items = ["- name: " + item for item in toc.split("- name: ")[1:]]
    write(users / "toc.yml", "".join(item.replace("Types and migration", "Time series types")
          for item in items if "https:" in item or (users / item.split("href: ")[1].strip()).is_file()))
    index = users / "index.md"
    write(index, re.sub(r"\((?:\.\./)+README.md\)", f"({GITHUB}/tree/{tag})", read(index)))
    guide = users / "getting-started.md"
    intro, code = read(guide).split("```csharp", 1)
    write(guide, intro.split("## Installation")[0] + f"""## Installation

```sh
dotnet new console -o Quickstart
dotnet add Quickstart package Chrono.TimeSeries --version {version}
```

Replace Quickstart/Program.cs with the following C# blocks in order and run
`dotnet run --project Quickstart`. See [the core API](xref:Chrono.TimeSeries).

```csharp""" + code)
    engineering = docs / "engineering"
    engineering.mkdir()
    write(engineering / "toc.yml", "- name: Release checks\n  href: index.md\n- name: Benchmarks\n  href: ../users/benchmarks.md\n")
    decision = "0001-stepwise-timeseries-abstraction.md"
    if (docs / "adr" / decision).exists():
        toc = engineering / "toc.yml"
        write(toc, read(toc) + f"- name: Stepwise series\n  href: ../adr/{decision}\n")
    write(engineering / "index.md", f"""# Reproduce the release checks

Check out [{tag}]({GITHUB}/tree/{tag}) and run the [unit tests]({GITHUB}/tree/{tag}/tests/Chrono.TimeSeries.Test) and [benchmarks](../users/benchmarks.md) from the repository root.

```sh
dotnet test tests/Chrono.TimeSeries.Test
dotnet run --project benchmarks/Chrono.TimeSeries.Benchmark -c Release
```

These releases predate the Lean reference checks. Results depend on hardware and runtime.
""")
    # Keep the shared runnable example compatible with these tagged constructors.
    hero = read(DOCS / "index.md").split("## Choose your tools")[0]
    hero = hero.replace('xref:Aion"', 'xref:Chrono.TimeSeries"')
    hero = hero.replace("using Aion;", "using Chrono.TimeSeries;")
    hero = hero.replace("TimeSeries<double>.Create", "new FixedSlotTimeSeries<double>")
    hero = hero.replace("with Aion for", "with Chrono for").replace("<h1>Aion</h1>", "<h1>Chrono</h1>")
    hero = hero.replace("Granularity.", "Period.")
    write(docs / "index.md", hero + f"""## Explore Chrono.TimeSeries {version}

[Choose a storage type](users/time-series-types.md) for fixed steps, irregular readings or calendar periods. Learn how [alignment](users/periods-and-alignment.md) affects writes and how [arithmetic](users/arithmetic-operations.md) handles missing observations.

## Check the evidence

The [tagged benchmark report](users/benchmarks.md) records 83.85 μs mean ordered access time for 10,000 fixed-slot readings. [Run the tests and measurements](engineering/index.md) on your hardware.

## Explore the preview

Named series, formulas and the Workbench example application are available in the [unreleased preview](versions.md). Workbench uses the libraries to import CSV data and compare calculations.

[NuGet {version}](https://www.nuget.org/packages/Chrono.TimeSeries/{version}) · [Release notes]({GITHUB}/releases/tag/{tag}) · [All versions](versions.md)

<!-- demo -->
""")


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
    # Archived releases used the project name as their default namespace.
    return ElementTree.parse(project).findtext(".//RootNamespace") or project.stem


def tutorials(root, projects):
    sample = root / "sample"
    sample.mkdir()
    has_extensions = len(projects) > 1
    refs = ""
    if has_extensions:
        refs = '<ProjectReference Include="../src/Aion.Testing/Aion.Testing.csproj" />'

    for project in projects:
        subprocess.run(["dotnet", "build", project, "-c", "Release", "-clp:ErrorsOnly"], cwd=root, check=True)
        refs += f'<ProjectReference Include="../src/{project.relative_to(root / "src").as_posix()}" />'
    write(sample / "sample.csproj", f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType></PropertyGroup><ItemGroup>{refs}</ItemGroup></Project>""")
    docs = root / "docs"
    pages = [docs / "index.md", docs / "users/getting-started.md", docs / "users/aggregation.md"]
    pages.extend(project.parent / "README.md" for project in projects if project.stem not in ("Aion", "Chrono.TimeSeries"))
    if has_extensions:
        pages.extend(docs / "users" / name for name in
                     ("arithmetic-operations.md", "time-series-types.md", "testing.md", "named.md"))
    program = []
    declarations = []
    for page in pages:
        blocks = re.findall(r"```csharp\n(.*?)```", read(page), re.S)
        if not has_extensions and page.name == "aggregation.md":
            blocks = blocks[:1]
        if not blocks:
            raise ValueError(f"No example in {page}")
        # Some tutorials build on the preceding block. Aggregation examples stand alone.
        examples = blocks if page.name == "aggregation.md" else ["\n".join(blocks)]
        for example in examples:
            code, marker, declaration = example.partition("public struct ")
            if marker:
                declarations.append(marker + declaration)
            program.append("{\n" + re.sub(r"^using (?:(?:Aion|Chrono)[^;]*|NodaTime);", "", code, flags=re.M) + "\n}")
    imports = "".join(f"using {root_namespace(p)};\n" for p in projects)
    if any(p.stem == "Aion.NodaTime" for p in projects):
        imports += "using NodaTime;\n"
    if has_extensions:
        imports += "using Aion.Testing;\n"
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
        number = version.removeprefix("aion-")
        for project in projects:
            if ElementTree.parse(project).findtext(".//Version") != number:
                raise ValueError(f"Version mismatch in {project}")
            if verify:
                package = project.stem.lower()
                with urlopen(f"https://api.nuget.org/v3-flatcontainer/{package}/index.json", timeout=30) as response:
                    if number not in json.load(response)["versions"]:
                        raise ValueError(f"{project.stem} {number} is unavailable on NuGet")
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
    links = {"index.html": f"Stable {release_label(STABLE)}", "preview/index.html": "Preview (unreleased)"}
    links.update({f"versions/{v}/index.html": release_label(v) for v in RELEASES})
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
                navigation(site, "", f"stable {version}")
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
