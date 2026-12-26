# Development process

How Xake.Dotnet is built, tested and released. The engine's process is in
[Xake's devprocess](https://github.com/OlegZee/Xake/blob/dev/docs/devprocess.md); this file
covers what differs here.

## Requirements

- .NET SDK 8.0 or newer. `global.json` pins `8.0.0` with `rollForward: latestMajor`.
- For `build.fsc.fsx`: the .NET 10 runtime, 10.0.14 or newer. Its compiler is the package
  `Xake.FSharp.Compiler`, so the SDK version does not matter.

## Branch workflow

1. Create a feature branch from `dev`, push it, open a pull request to `dev`
2. Wait for the checks (`build`, `build-fsc`, `xake-latest`, `windows`, `windows-arm64`), fix, merge
   with squash

The history-import pull requests (`tools/import-from-xake.py`) are merged with **"Create a merge
commit"**: a squash would drop the imported history, a rebase would rewrite it.

## Build and test

```bash
dotnet fsi build.fsx -- -- build test pack
```

- `build` compiles `src/dotnet` and `src/hermetic` into `out/<fwk>/` (msbuild, `dotnet build`).
- `test` runs the jobs of `testjobs.fsx` in parallel: `dotnet/server`, `hermetic/server`
  (serial, the compiler server is one per machine), `dotnet/jobs`, `dotnet/rest`,
  `hermetic/record|run|lock|rest`. Each job writes its trx and `console.log` into
  `out/test/<project>/<slice>/`. One job alone: `test::hermetic/run`; one project:
  `test-project::dotnet`. `-d FILTER=<regex>` narrows every job.
- `pack` builds the one package `out/pkg/Xake.Dotnet.<version>.nupkg` and checks it: a
  dependency on `Xake`, none on `Xake.Hermetic.Dotnet`, `Xake.Dotnet.dll/.xml` and
  `Xake.Hermetic.Dotnet.dll/.xml` in `lib/net462/` and `lib/netstandard2.0/`, no `Xake.dll`.
- `-d XAKE_VERSION=<version or range>` builds and tests against another `Xake` than the
  project file's range (CI's `xake-latest` uses `5.*-*`).

The test projects reference `src/dotnet` (and `src/hermetic`); the engine reaches them through
`src/dotnet`'s package reference.

## Versions

- **One package, one version line**: tag `vX.Y.Z` = package `Xake.Dotnet` X.Y.Z, both
  assemblies. The major follows the `Xake` major it targets (5.x on `Xake [5, 6)`); minors and
  patches are this repository's own.
- **The hermetic part is marked "API may change"**: an incompatible change in it is a minor
  version with a release-notes line, until that mark is removed.
- **The `Xake` range** is the `XakeVersion` property of `src/dotnet/Xake.Dotnet.fsproj`
  (`[<floor>, 6.0)`). The floor is the version this repository builds against; it moves only
  when the code needs a newer engine:

  ```bash
  dotnet fsi build.fsc.fsx -- -- bump-base -d XAKE_FLOOR=5.0.1   # default: the newest on nuget.org
  ```

  It refuses a version nuget.org does not list, rewrites the floor, re-imports the descriptions
  and updates the locks, where only `Xake` moves; commit the project file, descriptions, locks and
  `xake.fingerprints` together.

## The fsc build (`build.fsc.fsx`)

The libraries compiled by fsc from committed files, no msbuild for them: the descriptions
`src/*/xake.project.json` (written by `import` from the project files), the locks
`locks/<name>/Release.json` (written by `update-locks`), `xake.fingerprints` (one line per
description: the project files it was imported from). The script is a `Solution`
([hermetic/lock.md](hermetic/lock.md#a-solution-solution)): a lock names its description, and `build` stops when that changed.
A project file changed since `import` is a warning in `build` and an error in `check`.

- After a project-file change (a source file added, a package or the range moved): `import`
  **and** `update-locks`, then commit descriptions, locks and fingerprints, or CI's `build-fsc`
  fails.
- The compiler is a package, `Xake.FSharp.Compiler` at the version `FSC_TOOLSET` has in the script;
  the locks name it with its hash. Another compiler: change the variable, `update-locks`, commit
  the locks. The versions are published by
  https://github.com/OlegZee/xake-fsharp-compiler-pack.
- The script bootstraps on published packages (its first lines), separate from what it builds.

## Release

`publish.yml` runs on a tag `v*`: version = tag minus `v`, `build test pack`, then, in a job of its
own, `dotnet nuget push` of the one package with `--skip-duplicate`. A broken release is replaced
by the next patch, never re-published. A failed push alone is repeated with
`gh run rerun <run id> --failed`.

The push uses nuget.org's [Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing):
no API key is stored. Set up once:

- GitHub, Settings -> Environments: `nuget` (a restriction on deployment tags must allow `v*`);
- nuget.org, Trusted Publishing: a policy of the owner `olegz` with Repository Owner `OlegZee`,
  Repository `Xake.Dotnet`, Workflow File `publish.yml`, Environment `nuget`, the right to push new
  package versions, glob `Xake.Dotnet`.

Renaming the repository, the workflow file or the environment needs the policy changed too.

```bash
git checkout master && git pull && git merge --ff-only dev
git tag vX.Y.Z && git push origin master --tags
```

Checklist: `build test pack` and `build.fsc.fsx build check` green; the nuspec has `FSharp.Core`
8.0.100 and `Xake [<floor>, 6.0)`; release notes have the entry; `samples/fullframework.fsx`
runs after `build`.

### Bootstrapping note

`build.fsx` starts with `#r "nuget: Xake, <version>"`, `build.fsc.fsx` with the packages it
needs; both are published versions, bumped only after a release lands on nuget.org. To work
against an unreleased engine, pack Xake into a folder at a version nuget.org does not have and
pass the folder as an extra restore source for that shell only (for example
`export RestoreAdditionalProjectSources=/tmp/xake-feed`), with `NUGET_PACKAGES` pointing at a
scratch folder so the build does not shadow the release in `~/.nuget/packages/`. Nothing of it
goes into a commit.
