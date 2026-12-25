# Locked (hermetic) builds

Builds from lock files: `Xake.Hermetic.Dotnet`, an assembly of the package `Xake.Dotnet`.

**Start with [the guide](../hermetic-guide.md).** It has one script for each way to describe a project, CI and offline
builds, and troubleshooting. The pages here are the reference.

## The lock

| Page | What is in it |
|---|---|
| [lock.md](lock.md) | the file format; [`Solution`](lock.md#a-solution-solution), `Import.record`, `Locks.generate`, `csc { lock }`; building from a lock, applications, run folders, satellites. The table at its top lists the API |
| [description.md](description.md) | `xake.project.json` with a lock: `config`, `packages`, the import that writes it (its fields: [../description.md](../description.md)) |
| [versioning.md](versioning.md) | build numbers and suffixes without a new import |
| [../legacy-projects.md](../legacy-projects.md) | old-style (non-SDK) project files |
| [../fingerprints.md](../fingerprints.md) | `xake.fingerprints`: what a generated file was made from |

## Machines

| Page | What is in it |
|---|---|
| [workflows.md](workflows.md) | developer, teammate, CI, release and offline, step by step, with runner configurations; WPF, generated resources |
| [hermetic-mode.md](hermetic-mode.md) | `HERMETIC=on`: the rule, what each input needs, every message |
| [restore.md](restore.md) | fetching the packages a lock names, package folders |

## After the build

| Page | What is in it |
|---|---|
| [nuget-sbom.md](nuget-sbom.md) | `Sbom`: CycloneDX 1.6 per assembly and per package, from the lock |
| [verify.md](verify.md) | `Verify`: compare a shipped file with your build |
| [pack.md](pack.md) | `Pack`: zip and nupkg with the same bytes every time |
| [signing.md](signing.md) | `Sign`: Authenticode and NuGet signing with your signer |
| [strongname.md](strongname.md) | `StrongName`: stamps, checksums, strong names |

## Background

[Architecture](../hermetic-architecture.md): the design, the evidence and the limits, for maintainers.
[History](history.md): releases up to 4.0.0. [`Project.import`](project-import.md): the older import.
The tasks themselves: [../tasks.md](../tasks.md), [../csc-syntax.md](../csc-syntax.md). The engine:
[Xake's docs](https://github.com/OlegZee/Xake/blob/dev/docs/index.md).
