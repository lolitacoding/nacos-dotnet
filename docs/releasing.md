# Releasing

A git tag is the only thing that publishes. Every job that guards a release runs on the tag, and
packages and release notes are validated before the feed sees them. The version comes from the
tag through [MinVer](https://github.com/adamralph/minver), with an explicit tag version override
for an independent AI package release.

## Version scheme

SDK release tags are `v<semver>`, and the package version is the tag without the `v`:

| Ref | Package version |
| --- | --- |
| a commit before the first tag | `0.1.0-preview.0.<height>` |
| `v0.1.0-preview.1` on the commit | `0.1.0-preview.1` |
| a commit after `v0.1.0-preview.1` | `0.1.0-preview.1.<height>` |
| `v0.1.0` on the commit | `0.1.0` |
| a commit after `v0.1.0` | `0.1.1-preview.0.<height>` |
| `v0.2.0-preview.1` on the commit | `0.2.0-preview.1` |
| `v0.3.0-preview.1` on the commit | `0.3.0-preview.1` |
| `v0.3.0` on the commit | `0.3.0` |
| `ai-v0.3.0` on the commit | `0.3.0`, AI package only |

`<height>` is the number of commits since the tag, so every push produces a version that is ordered
and unique even before the next tag exists. `MinVerMinimumMajorMinor` supplies the initial
`0.1` floor. A later tag such as `v0.2.0-preview.1` establishes that version directly.

The first AI adapter is prepared separately as `Lolitacoding.Nacos.Extensions.AI` 0.3.0, using
`ai-v0.3.0`. The four SDK packages were already published under `v0.3.0` on 2026-12-31; keep
that tag and those packages intact. An `ai-v<semver>` tag requires the matching `v<semver>` core
tag and an unchanged `src/Lolitacoding.Nacos` tree. CI overrides MinVer with the AI tag version
and packs only the AI project, whose core dependency is restored from NuGet for consumer checks.
Future SDK releases such as `v0.3.1` publish the normal five-package set.

## What a tag runs

All gates, then the push:

| Job | What it proves |
| --- | --- |
| Build and unit tests | Release build with warnings as errors, the full unit suite, offline Pages checks and release-note parsing checks |
| Native AOT publish | the core sample and AI smoke sample publish under `win-x64` with trim and AOT warnings as errors; the AI sample runs with JSON reflection disabled |
| Integration tests (five jobs) | the base suite on 3.0.2, 3.2.4 and 3.3.0, the AI registry on 3.2.4, the agent registry and lock service on 3.3.0 |
| Pack and validate | five matching package pairs and five isolated consumers for an SDK release; one AI package pair and one consumer for an `ai-v*` release; validates assemblies, README, nuspec, dependencies, symbols and exact release notes |
| Publish | downloads that artifact, signs in through nuget.org with the GitHub OIDC token and pushes it; it never re-packs |
| GitHub Release | uses the validated notes artifact after the NuGet push, marks preview versions as prereleases and preserves an existing release on rerun; an AI-only release does not replace the latest SDK release |

The publish job needs all of the above. It also requires the repository variable
`NUGET_PUBLISH_ENABLED` to be `true`; while it is unset or `false` the job is skipped and a tag is a
full rehearsal of everything except the push.

## Package verification

The development release set after 0.3.0 is `Lolitacoding.Nacos`,
`Lolitacoding.Nacos.Extensions.Configuration`, `Lolitacoding.Nacos.Extensions.ServiceDiscovery`,
`Lolitacoding.Nacos.Extensions.AI` and `Lolitacoding.Nacos.AspNetCore`. The AI adapter adds
`Microsoft.Extensions.AI` and `ModelContextProtocol.Core` dependencies. Its isolated consumer
checks prompt rendering and registration without opening connections.

The SDK's `v0.3.0` release contains the same set without `Lolitacoding.Nacos.Extensions.AI`;
`-FromNuGet -Version 0.3.0` continues to verify those four packages. Use `-AIOnly` to select
the independently released AI package at that version. The main assembly provides
the DI, hosted service and health check extensions. Existing versions of
`Lolitacoding.Nacos.Extensions.DependencyInjection`
stay on NuGet. Remove references to that package and recompile when upgrading.
[0.3.0 migration guide](migration-to-0.3.0.md)

Use a fresh output directory. The local check derives the version from the selected package set.
On a release tag CI also requires the package version to match that tag.

```powershell
dotnet pack Lolitacoding.Nacos.slnx -c Release -o ./artifacts/packages -p:ContinuousIntegrationBuild=true
pwsh -NoProfile -File ./tools/test-packages.ps1 -Packages ./artifacts/packages
pwsh -NoProfile -File ./tools/test-sync-site.ps1
pwsh -NoProfile -File ./tools/test-release-notes.ps1
```

The full package check creates five temporary .NET 11 projects outside the repository with one
exact package reference each and a new package cache. NuGet source mapping confines SDK
packages to the local feed. Use `-DependencySource <absolute-path>` for an offline feed of
third-party dependencies. Each project restores, builds and runs without a Nacos server.
The checks compare the resolved SDK packages and output assemblies against the expected set
to catch old DI references, unintentional sibling dependencies and version drift.

For the independent AI 0.3.0 release, pack just the adapter into a fresh directory:

```powershell
dotnet pack src/Lolitacoding.Nacos.Extensions.AI/Lolitacoding.Nacos.Extensions.AI.csproj -c Release -o ./artifacts/ai-packages-0.3.0 -p:ContinuousIntegrationBuild=true -p:MinVerVersionOverride=0.3.0
pwsh -NoProfile -File ./tools/test-packages.ps1 -Packages ./artifacts/ai-packages-0.3.0 -AIOnly
```

`-AIOnly` expects one `.nupkg` and one `.snupkg`, derives the AI version from the archive name
and creates one isolated consumer. Source mapping confines the AI package to that local feed;
its same-version core dependency comes from `DependencySource`, which defaults to nuget.org.
This verifies compatibility with the published core rather than a second local core build.

After the preview is indexed, repeat the consumer check using only nuget.org. Repeat for
the stable release when available, substituting the actual versions being verified.

```powershell
pwsh -NoProfile -File ./tools/test-packages.ps1 -FromNuGet -Version 0.3.0-preview.1
pwsh -NoProfile -File ./tools/test-packages.ps1 -FromNuGet -Version 0.3.0
```

After the independent AI package is published and indexed, verify it with:

```powershell
pwsh -NoProfile -File ./tools/test-packages.ps1 -FromNuGet -Version 0.3.0 -AIOnly
```

## Publishing

Publishing uses nuget.org's trusted publishing, so the repository stores no long-lived key. Three
things are set up once:

1. On nuget.org, with two-factor authentication enabled, add a Trusted Publishing policy for
   repository owner `lolitacoding`, repository `nacos-dotnet`, workflow file `ci.yml` and no
   environment.
2. In the GitHub repository, add the secret `NUGET_USER` holding the nuget.org profile name (not
   the email address).
3. Add the repository variable `NUGET_PUBLISH_ENABLED` = `true`.

At publish time the job exchanges the GitHub OIDC token for a nuget.org key. The key is valid for
one hour and an OIDC token can be exchanged only once, so the login step sits immediately before
the push and a re-run requests a fresh key. `--skip-duplicate` makes that re-run harmless: a
version that is already on the feed is skipped instead of failing the job.

To rehearse without publishing, push the tag while `NUGET_PUBLISH_ENABLED` is unset, confirm every
job is green and that the `nuget-packages` artifact holds the expected package set and
`release-notes.json`, then set the variable and re-run the workflow from the Actions tab. A re-run
keeps the tag as its ref, so the publish condition still holds. The policy and `NUGET_USER` are only
read by the publish job, so they can be added at the same time as the variable.

A published version can be unlisted but not replaced, so a fix is always a new tag.

## API key fallback

A deployment that cannot use GitHub OIDC can publish with a long-lived key instead. Add the secret
`NUGET_API_KEY`, scoped to push new packages and `Lolitacoding.*`, and replace the login step with
the key itself:

```yaml
- run: >
    dotnet nuget push ./artifacts/*.nupkg
    --api-key ${{ secrets.NUGET_API_KEY }}
    --source https://api.nuget.org/v3/index.json
    --skip-duplicate
```

Rotate the key before it expires. This is otherwise the same path: the tag, the gates and
`--skip-duplicate` are unchanged.

## Release checklist

1. Build the solution in Release, run the unit tests and verify CI on the exact commit to tag.
2. For a stable release, review the public API and promote the approved declarations from
   `PublicAPI.Unshipped.txt` to `PublicAPI.Shipped.txt` in each package before tagging.
3. Include a changelog entry with migration instructions and actual verification results.
   `v<version>` matches the heading `[<version>]`; `ai-v<version>` matches `[AI-<version>]`.
   CI rejects missing, duplicate or empty entries before publication and saves the validated
   content in `release-notes.json`. Publish and verify a preview before tagging the stable
   release. Use `git tag v<version> <commit>` and `git push origin v<version>` for SDK releases,
   or the `ai-v<version>` prefix for an independent AI release.
4. Check the tag workflow, including Publish, and the version of the selected package set.
5. Verify the selected package pages on nuget.org and run the matching `-FromNuGet` check.
   Check that the GitHub Release job published the matching [changelog](../CHANGELOG.md) entry.
6. Check the [Pages workflow](../.github/workflows/pages.yml) and the published install command.
   Pages chooses the highest numeric stable tag and waits for all required packages on NuGet.
   Tags before 0.3.0 require the historical five packages with the standalone DI adapter.
   Version 0.3.0 requires four packages. Later versions require the five packages with the AI
   adapter. An incomplete index or network failure beyond the retry window leaves
   the previous deployment live. The independent `ai-v0.3.0` release does not change the SDK
   version selected for Pages or replace the latest SDK GitHub Release. Rerun Pages once
   indexing is complete.
