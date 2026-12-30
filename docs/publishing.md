# Maintaining the Aion website

Use the SDK in [global.json](../global.json), Git with the release tags and Python 3.12. The build uses the repository's pinned DocFX tool and the Python standard library. Run commands from the repository root.

## Preview a guide

```sh
dotnet tool restore
dotnet docfx docs/docfx.json --serve
```

Open the URL printed by DocFX. This builds the checkout as unreleased documentation in `docs/_site`. For version navigation, video integration and validation, use the complete build.

## Reproduce the Pages artifact

```sh
git fetch origin --tags
dotnet tool restore
python scripts/docs.py --verify-packages
python -m http.server 8080 --bind 127.0.0.1 --directory .docfx
```

Inspect [stable](http://127.0.0.1:8080/Aion/), [preview](http://127.0.0.1:8080/Aion/preview/) and the **Versions** menu. Serve `.docfx/Aion` instead to test the domain root. Stop the server with Ctrl+C. Upload only `.docfx/Aion/`. Omit `--verify-packages` to skip the live NuGet index lookup during local edits.

DocFX reads the three public library projects, their XML comments and the guide tree. Keep the content and media allowlists narrow. Package pages include the source READMEs. Agent instructions, build scripts, test projects, the application and raw validation logs stay outside the artifact. Link to evidence in GitHub. Use DocFX symbol links such as `[Periods](xref:Aion.Granularity)` in place of copied API declarations.

The full build starts in fresh temporary directories. It runs the landing and getting-started examples and the first aggregation example against each revision. The current build also runs the other aggregation examples, storage, arithmetic, testing and extension walkthroughs. Extend `tutorials` in [the builder](../scripts/docs.py) for new runnable tutorials. DocFX warnings fail the build. [The validator](../scripts/check_docs.py) checks generated HTML links, assets, anchors, version navigation and search indexes. External websites are outside this check.

## Release policy

[releases.json](releases.json) maps verified versions to commit IDs. Use keys such as `aion-0.1.0` for Aion. The highest Aion version supplies the root once available. Earlier numeric keys preserve the Chrono archive URLs. Every entry also builds under `versions/<version>/`. The two pre-DocFX releases use their tagged projects and guides with a shared layout, pinned installation steps and a compatible introductory example. These releases contain only Chrono.TimeSeries. The preview uses the checkout under `preview/`. On Pages that checkout is main. On a pull request it includes the proposed changes.

1. Prepare version-appropriate guides, XML comments and package installation steps before tagging. For future releases, ensure the tagged DocFX content includes the release instructions. The builder rejects the current unreleased quickstart on a new tag. If a tag lacks compatible docs, keep the last verified stable site and add a reviewed adapter for that revision.
2. After publication check [GitHub releases](https://github.com/rweritz/Chrono/releases) and NuGet for every included package. Add the release and the output of `git rev-list -1 Aion-v<version>` to the manifest in a pull request. Retain all previous entries. The workflow checks the tag commit, project versions and NuGet indexes.
3. Review the artifact before merging. The deployment replaces the entire site, including archives. No publishing step creates a release or pushes packages.

Keep preview and RC versions out of `releases.json`. See the [NuGet prerelease proposal](engineering/prereleases.md) for the candidate workflow and documentation policy.

## Enable GitHub Pages

The read-only `pages-configuration` job checks that the repository uses the GitHub Actions source. A failed check blocks deployment. The build job still produces a reviewable site when the settings check fails.

In repository **Settings → Pages**, select **GitHub Actions** as the source. Permit deployments from main in the **github-pages** environment and allow the actions used by [docs.yml](../.github/workflows/docs.yml). Merge to main or manually run **Documentation** on main. Pull requests produce a downloadable `aion-docs` artifact with read-only repository access. Only the deployment job receives Pages write and OIDC permissions.

The project URL is [rweritz.github.io/Chrono](https://rweritz.github.io/Chrono/). Internal site routes use relative paths. For a future move to `aion.excribe.dev`, configure that subdomain separately in Pages, update the public links in this guide, README and standalone guides, and verify HTTPS. Leave the existing Excribe site unchanged.

## Enable the product demonstration

Publish the edited video on the Excribe YouTube channel. Upload and check the captions on YouTube. Keep masters, project files and large video files in private storage. Add the following reviewed files under `docs/media/` together.

- `video.url` contains the single canonical watch URL in the form `https://www.youtube.com/watch?v=<video ID>`.
- `poster.webp` is a lightweight local landscape poster.
- `captions.vtt` contains the accessible WebVTT track uploaded to YouTube.
- `transcript.txt` provides the full text, including relevant visual information.

Without the URL the assembled pages omit the demo. With it, the build checks the URL and requires the assets. The local button loads a privacy-enhanced player only on activation. Verify keyboard activation, subtitles, transcript and the direct link in the complete build. Use a demonstration appropriate for all displayed versions or scope it in the builder before enabling it.
