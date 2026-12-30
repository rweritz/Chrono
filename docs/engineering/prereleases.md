# Proposed NuGet previews and release candidates

Chrono currently publishes stable releases through release-please. This proposal adds an opt-in way to test upcoming changes in a real project before the stable release. The versions below are examples. Check [GitHub releases](https://github.com/rweritz/Chrono/releases) for published builds.

## Choose a channel

| Example version | When to publish | What consumers should expect |
| --- | --- | --- |
| `0.4.0-preview.1` | A feature needs feedback from downstream projects | APIs and behavior may change |
| `0.4.0-rc.1` | The intended API is complete and migration notes are ready | Only fixes for release blockers are expected |
| `0.4.0` | The final candidate passes acceptance checks | The regular stable release |

Use the target version from the release PR. Increment each channel's numeric suffix for every new candidate. Under [NuGet version ordering](https://learn.microsoft.com/en-us/nuget/concepts/package-versioning), `preview.2` precedes `preview.10`, then `rc.1`, then stable for the same base version. Skip the preview stage when a change only needs a final compatibility check.

## Proposed maintainer workflow

1. **Select the build.** A maintainer manually dispatches a separate workflow on main with the target version, channel, positive sequence number and full commit SHA. Require a reviewed commit on main with passing CI. Reject an existing version or tag, a base version at or below stable, or a preview after the first RC for that target. Serialize runs per target version.
2. **Build once.** Check out that SHA. Test and pack Core, NodaTime and Formulas together with one version. Leave the project files, release-please manifest and stable workflow unchanged. Record the SHA, package hashes and test results in a review artifact. Give this job read-only access.
3. **Test as a consumer.** Inspect the generated package manifests. Restore a fresh console project from a local feed with an empty package cache, referencing only Formulas. Check that the resolved graph contains the candidate versions of Formulas and Core. Run the [formula example](../users/formulas.md). Also test the [core quickstart](../users/getting-started.md) with a Core-only reference. For an RC, review breaking changes and upgrade an existing consumer.
4. **Approve and publish.** Require environment approval for a separate publishing job. Use [NuGet Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing) scoped to the repository, workflow and environment. Grant OIDC token access only to that job. Verify artifact hashes and push the reviewed packages in dependency order, Core, NodaTime, then Formulas. Run the consumer checks again against nuget.org after indexing.
5. **Announce the candidate.** Create the tag `candidates/Chrono.TimeSeries-v0.4.0-rc.1` at the tested SHA and mark its GitHub release as a prerelease. Include exact install instructions, known issues, migration notes and a feedback link. Keep prerelease tags separate from stable release-please version discovery. Verify this behavior before enabling the workflow.

### Local packaging rehearsal

From a clean checkout, run this Bash example with the .NET SDK selected by the repository. It only creates local packages.

```bash
set -eu
version=0.4.0-rc.1
for project in Chrono.TimeSeries Chrono.TimeSeries.NodaTime Chrono.TimeSeries.Formulas; do
  dotnet pack "src/$project" -c Release -p:Version="$version" -o .docfx/rc-feed
done
```

The projects already set `Version`, so pass the full [pack version](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-pack). A plain dependency version in a NuGet manifest is a minimum. Inspect the resolved versions in `obj/project.assets.json` to catch unexpected substitutions.

## Trying a published candidate

Once the example version is available, a consumer can opt in from a .NET 10 console project with an [exact version range](https://learn.microsoft.com/en-us/nuget/concepts/package-versioning#version-ranges).

```sh
dotnet add package Chrono.TimeSeries.Formulas --version "[0.4.0-rc.1]"
dotnet list package --include-transitive
```

For Core alone, use the package ID `Chrono.TimeSeries`. In Visual Studio, enable **Include prerelease** and choose the intended version. To leave the trial, restore the previous project and lock files and rerun `dotnet restore`.

## Documentation and recovery

Keep the stable homepage and stable release manifest unchanged. The moving preview describes main. For each published candidate, proposed documentation under `candidates/<version>/` would use the tagged source, an explicit prerelease banner and pinned package instructions. Add a separate candidate manifest and builder support before advertising those URLs. Until then, link to the tagged guides from the prerelease notes.

If a push partially succeeds, verify which packages are already public and retry only missing packages from the reviewed artifact. If the contents need to change, issue a new sequence number for all three packages. Unlist defective builds and document the replacement. Existing consumers may still have the older version installed.

After RC acceptance, use the normal release PR for stable. Compare its source with the approved candidate and cut another RC if product code or dependencies changed. Rebuild and test with the stable version, verify that no Chrono dependency points to a prerelease, and update stable documentation only after all packages are available.
