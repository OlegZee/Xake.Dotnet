# Brief: masks in the locks of plain `csc` / `fsc` blocks

Status: decided and implemented, 2026-12-25.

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
and lands in the same PR (owner).

**2. `Sources` stay the files and the only truth; the masks are a stamp on them.** `SourceMasks:
SourceMasks option`, a new field of `Csc` and `Fsc`, holds the masks together with the files they named. Its
constructor is private: only `ofSettings` makes it. The member `Masks` returns the masks while `Sources`
(generated files aside) are still the files of the stamp, else `[]`, and the lock asks only `Masks`. So a script
that changes `Sources` voids the masks by that, and the lock records the files. The masks are absolute, in
the order of the script, an exclude with `!`. The folders shared with the project root are its real path, the
rest is mask text (escapes kept), whether the script wrote a relative mask, a `basedir`, or an absolute mask.
There are none when no include has a wildcard. Because the stamp travels with the resolved record, `resolve`
followed by `Lock.record`, `Lock.build` or `Lock.verify` works without a new API.

Considered and rejected (2026-12-25, after an independent review):

- *A plain list `SourceMasks: string list`* (the first version of PR #33): after `{ c with Sources = ... }` the lock
  held the mask while another file was compiled, and the gate passed.
- *One field of an algebraic type* (`File | Mask | Exclude`) in place of `Sources`: breaks a public core record in a
  minor version; an entry read from a lock has no files yet, so reading its sources would throw; the
  hermetic assembly would need a public way to make masks and files separately, which opens the hole again.
  No script found (this repository, Xake, the wiki, 60 local scripts) changes or reads `Csc.Sources`.
- *Masks kept in `Sources`, expanded by the runner*: `Args` would not be the command line, and the runner could not
  tell the mask `B[1].cs` from the file.

**3. The lock** writes the masks into `Sources`, in the form a C# description's lock has today (owner,
2026-12-25: the same as the project files; no new key):

```json
"Sources": [ "$(ProjectRoot)/src/**/*.cs", "!$(ProjectRoot)/src/obj/**/*" ]
```

An explicit list of files is written as today. An escape in a block's mask (`\(`) survives the lock; the
one in a description's mask stays open (`docs/features/mask-escapes/`).

**4. Comparison** (`Lock.buildWith`, `verify`): the lock's `Sources` must equal the block's masks, or,
for a lock recorded earlier, its files. Neither side has to guess whether a line is a mask.

**5. Build** (`Lock.buildWith`): the recorded entry is compiled with the files the block has just
resolved. The settings are always at hand there, so nothing is expanded from the lock. Only
`Lock.compile` of a lock on its own expands the masks, in the order a fileset lists files.

**F#.** The same. An explicit list stays a list, in compile order. A mask in the script already leaves
the order to the fileset, and keeps doing so.

## Compatibility

- An existing lock reads and gates as before, including its failure on an added file, until it is
  recorded again (`update-locks`); then its `Sources` changes once.
- An older `Xake.Dotnet` cannot build such a lock: it reports every file as a difference.
- A script that builds a whole `Csc` / `Fsc` record by hand needs the new field (`SourceMasks = None`); `{ c with ... }` does not.

## The price

A new source file no longer shows in the lock's diff, and CI no longer stops on it. This reverses,
for sources only, the rule of 2026-09-24 ("a source added is a drift"). References, packages, the
compiler and the options are gated as before.

## Not included

- `resources` given by a mask: they go into the options as files and get stale the same way. A second step.
- `ref` masks: every reference is hashed, the list must stay.
- `Project.import`: `Import.record` is its replacement and keeps masks.
- A `casesensitive` fileset: stays a list of files.

## Decisions (owner, 2026-12-25)

1. Masks always, whenever a lock is recorded.
2. Masks inside `Sources`, as the locks of project files have them.
3. The tracking fix in the same PR, with a look at the other dependencies (below).

## Dependencies, as found

Missing and fixed: the masks of `src` and `resources`; the lock, for the build that records it. Missing and
left: the masks of `ref` (a mask such as `out/*.dll` names the outputs of other rules, the target's own
included, so tracking it could make builds rerun or reference themselves); `global.json` and the SDK it
selects.

## Tests

For csc and fsc: a file added, removed and renamed under a mask rebuilds, the lock's bytes stay; the
mask changed in the script is a drift; an old lock passes and still fails on an added file; an explicit
list keeps its order and its lock; `resolve` + `Lock.record` + `Lock.verify`; `Lock.compile` alone; a
root under `(x86)[1]`; under `CI=on` an added file builds.
