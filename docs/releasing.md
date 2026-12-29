# Releasing

A git tag is the only thing that publishes. Every job that guards a release runs on the tag, the
packages are built once and validated before the feed sees them, and the version comes from the tag
through [MinVer](https://github.com/adamralph/minver).

## Version scheme

Tags are `v<semver>`, and the version of a package is the tag without the `v`:

| Ref | Package version |
| --- | --- |
| a commit before the first tag | `0.1.0-preview.0.<height>` |
| `v0.1.0-preview.1` on the commit | `0.1.0-preview.1` |
| a commit after `v0.1.0-preview.1` | `0.1.0-preview.1.<height>` |
| `v0.1.0` on the commit | `0.1.0` |
| a commit after `v0.1.0` | `0.1.1-preview.0.<height>` |
| `v0.2.0-preview.1` on the commit | `0.2.0-preview.1` |

`<height>` is the number of commits since the tag, so every push produces a version that is ordered
and unique even before the next tag exists. `MinVerMinimumMajorMinor` supplies the initial
`0.1` floor. A later tag such as `v0.2.0-preview.1` establishes that version directly.

## What a tag runs

All gates, then the push:

| Job | What it proves |
| --- | --- |
| Build and unit tests | Release build with warnings as errors, the full unit suite |
| Native AOT publish | the sample still publishes under `win-x64` with every `IL2xxx`/`IL3xxx` warning an error |
| Integration tests (five jobs) | the base suite on 3.0.2, 3.2.4 and 3.3.0, the AI registry on 3.2.4, the agent registry and lock service on 3.3.0 |
| Pack and validate | exactly five `.nupkg` and five `.snupkg`, each with its `lib/net11.0` assembly, README and nuspec |
| Publish | downloads that artifact, signs in through nuget.org with the GitHub OIDC token and pushes it; it never re-packs |
| GitHub Release | publishes the matching changelog entry after the NuGet push, marks preview tags as prereleases and preserves an existing release on rerun |

The publish job needs all of the above. It also requires the repository variable
`NUGET_PUBLISH_ENABLED` to be `true`; while it is unset or `false` the job is skipped and a tag is a
full rehearsal of everything except the push.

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
job is green and that the `nuget-packages` artifact holds the expected version for all five ids,
then set the variable and re-run the workflow from the Actions tab. A re-run keeps the tag as its
ref, so the publish condition still holds. The policy and `NUGET_USER` are only read by the publish
job, so they can be added at the same time as the variable.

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
3. Tag the verified commit and push that tag, for example `git tag v0.1.0 <commit>` followed by
   `git push origin v0.1.0`.
4. Check the tag workflow, including Publish, and the version of all five packages.
5. Verify the five package pages on nuget.org and restore their exact versions in a clean consumer
   project using only nuget.org. Check that the GitHub Release job published the matching
   [changelog](../CHANGELOG.md) entry.
6. Check the [Pages workflow](../.github/workflows/pages.yml) and the published install command.
   Pages waits for all five stable packages to appear on NuGet. If indexing takes longer than
   the retry window, rerun Pages once all five are available.
