# Brief: masks in the locks of plain `csc` / `fsc` blocks

Status: proposal, 2026-12-25; the decisions below are the owner's to make.

## Problem

`csc { src !!"src/*.cs"; lock "locks/app.json" }` writes the files the mask named at that moment into
the lock. A lock from a csproj (`Import.record`) or from a C# description keeps the mask. Checked on 5.1.0,
after adding `src/B.cs`:

| Block | Next build | Clean build (CI) |
|---|---|---|
| `csc { project }` | compiles B | compiles B |
| `csc { src }`, no lock | **skipped**, B is not compiled | compiles B |
| `csc { src; lock }` | **skipped**, B is not compiled | fails: the lock is stale (documented; not run) |

Two causes:

1. `Csc.ofSettings` / `Fsc.ofSettings` expand `src` with `toFileList`, which records no dependency;
   descriptions use `getFiles`, which does.
2. The resolved `Csc` / `Fsc` has only `Sources`, a list of files. The masks are gone before the lock sees it.

## Goal

A file added, removed or renamed under a mask rebuilds the target and leaves the lock as it is. A
change of the mask itself is still a drift.

## Design

**1. Tracking.** `ofSettings` reads `src` through `getFiles`. This fixes the case without a lock too,
and can go first as a PR of its own.

**2. `SourceMasks: string list`, a new field of `Csc` and `Fsc`,** filled by `ofSettings` from the `src`
fileset: absolute masks in the order of the script, an exclude with `!`. Empty when no include has a
wildcard. `Sources` keeps the files, in today's order, so the compiler's command line does not
change. Because the masks travel with the resolved record, `resolve` followed by `Lock.record`,
`Lock.build` or `Lock.verify` works without a new API.

**3. The lock** writes the masks under a key of their own, instead of `Sources`:

```json
"SourceMasks": [ "$(ProjectRoot)/src/**/*.cs", "!$(ProjectRoot)/src/obj/**/*" ]
```

Roots are tokenized in mask spelling (`Roots.tokenizeMask`, `expandMask`), so `\(` and a root under
`(x86)` survive. An explicit list of files is written as `Sources`, as today.

**4. Comparison** (`Lock.diff`): both sides have masks: the masks are compared, the files are not.
The lock has files only: as today.

**5. Build** (`Lock.buildWith`): the recorded entry is compiled with the files the block has just
resolved. The settings are always at hand there, so nothing is expanded from the lock. Only
`Lock.compile` of a lock on its own expands the masks, in the order a fileset lists files.

**F#.** The same. An explicit list stays a list, in compile order. A mask in the script already leaves
the order to the fileset, and keeps doing so.

## Compatibility

- An existing lock reads and gates as before, including its failure on an added file, until it is
  recorded again (`update-locks`); then its `Sources` becomes `SourceMasks` once.
- An older `Xake.Dotnet` cannot build a lock with `SourceMasks`: it reports every file as a difference.
- A script that builds a whole `Csc` / `Fsc` record by hand needs the new field; `{ c with ... }` does not.

## The price

A new source file no longer shows in the lock's diff, and CI no longer stops on it. This reverses,
for sources only, the rule of 2026-09-24 ("a source added is a drift"). References, packages, the
compiler and the options are gated as before.

## Not included

- `resources` given by a mask: they go into the options as files and get stale the same way. A second step.
- `ref` masks: every reference is hashed, the list must stay.
- `Project.import`: `Import.record` is its replacement and keeps masks.
- A `casesensitive` fileset: stays a list of files.
- Descriptions keep masks in `Sources`; moving them to `SourceMasks` would give one form, and also fix the
  escape left open in `docs/features/mask-escapes/`. It rewrites committed locks, so separately.

## Decisions for the owner

1. Masks by default when a lock is recorded (proposed), or only on request, by an operation in the block?
2. A key of its own, `SourceMasks` (proposed: a reader knows what it holds), or masks inside `Sources`, as
   descriptions do?
3. The tracking fix (step 1) as a separate PR first (proposed), or together?

## Tests

For csc and fsc: a file added, removed and renamed under a mask rebuilds, the lock's bytes stay; the
mask changed in the script is a drift; an old lock passes and still fails on an added file; an explicit
list keeps its order and its lock; `resolve` + `Lock.record` + `Lock.verify`; `Lock.compile` alone; a
root under `(x86)[1]`; under `CI=on` an added file builds.
