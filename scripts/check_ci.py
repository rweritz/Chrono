"""Check test project coverage, workflow permissions and .NET release version updates."""

import json
from pathlib import Path
import xml.etree.ElementTree as ET

import yaml


def check_workflow(path):
    # BaseLoader keeps the Actions "on" key and permission values as strings.
    workflow = yaml.load(path.read_text(encoding="utf-8"), Loader=yaml.BaseLoader)
    defaults = workflow.get("permissions")
    if not isinstance(defaults, dict) or any(level not in ("read", "none") for level in defaults.values()):
        raise ValueError(f"{path} must declare explicit, read-only workflow permissions")
    events = workflow["on"]
    runs_on_pr = "pull_request" in events or "pull_request_target" in events
    for name, job in workflow["jobs"].items():
        permissions = job.get("permissions", defaults)
        if not isinstance(permissions, dict):
            raise ValueError(f"{path} ({name}) must scope permissions individually")
        if runs_on_pr and permissions.get("contents") == "write":
            raise ValueError(f"{path} ({name}) grants repository write access on pull requests")
    return workflow


def check_release(workflow):
    steps = workflow["jobs"]["release-please"]["steps"]
    action, = [step for step in steps if step.get("uses", "").startswith("googleapis/release-please-action@")]
    inputs = action["with"]
    if "token" in inputs:
        raise ValueError("Use release-please's default job token to avoid expiring release credentials")
    config = json.loads(Path(inputs["config-file"]).read_text(encoding="utf-8"))
    manifest = json.loads(Path(inputs["manifest-file"]).read_text(encoding="utf-8"))
    published = set(workflow["env"]["NUGET_PROJECTS"].split())
    if not manifest or config["packages"].keys() != manifest.keys():
        raise ValueError("Release packages and manifest paths differ")

    managed = set()
    for directory, package in config["packages"].items():
        if package.get("release-type", config.get("release-type")) != "simple":
            raise ValueError(f"{directory} requires the simple release type with XML version updates")

        updated = set()
        for entry in package.get("extra-files", []):
            if not isinstance(entry, dict) or not entry["path"].endswith(".csproj"):
                continue
            path = Path(directory) / entry["path"]
            if entry["type"] != "xml":
                raise ValueError(f"{path} requires an XML updater")
            project = ET.parse(path).getroot()
            # Evaluate the configured //Project/... selector including the root.
            document = ET.Element("document")
            document.append(project)
            matches = document.findall("." + entry["xpath"])
            if (
                len(matches) != 1
                or matches != project.findall("./PropertyGroup/Version")
                or matches[0].text != manifest[directory]
            ):
                raise ValueError(f"{path} {entry['xpath']} must select one Version matching {manifest[directory]}")
            updated.add(project.findtext("./PropertyGroup/PackageId", path.stem))
        if package["package-name"] not in updated:
            raise ValueError(f"Missing XML version update for {package['package-name']}")
        managed.update(updated)
    if managed != published:
        raise ValueError(f"Published packages and version updaters disagree on {sorted(managed ^ published)}")


def check_test_projects():
    solution = ET.parse("Chrono.slnx")
    included = {Path(p.attrib["Path"].replace("\\", "/")) for p in solution.iter("Project")}
    projects = Path("tests").rglob("*.csproj")
    missing = {p for p in projects if not {"bin", "obj"}.intersection(p.parts)} - included
    if missing:
        raise ValueError(f"Add test projects to Chrono.slnx so CI runs them: {sorted(map(str, missing))}")


if __name__ == "__main__":
    check_test_projects()
    workflows = {
        path.name: check_workflow(path)
        for path in Path(".github/workflows").iterdir()
        if path.suffix in (".yml", ".yaml")
    }
    check_release(workflows["release.yml"])
