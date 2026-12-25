# Tracker: lock-masks

- [x] Problem reproduced on 5.1.0 (with a lock and without one)
- [x] Design and the owner's decisions: `brief.md`
- [x] Dependencies: `Impl.trackedFiles` (`src`), `Impl.trackResources`, the lock in the build that records it (`Lock.buildWith`)
- [x] The stamp `SourceMasks` and the member `Masks` in `Csc`, `Fsc` (`Impl.sourceMasks`): `Sources` are the only truth; `Lock.format`, `diff`, `buildWith`; `Lock.expandMasks` for a lock compiled alone
- [x] Tests: `LockMaskTests.fs`, in the folders `plain` and `Foo (x86)[1]`
- [x] F# descriptions with masks (`Described.masksOf`): PR #32 had broken them on `dev` (`fs/[*].fs`, no release has it); now the lock keeps the mask
- [x] `Impl.sourceMasks` tested in `src/dotnet.tests` too, which CI runs on Windows
- [x] A listed file with brackets in its name (`B[1].cs`) was dropped by `Locks.compileAs` after PR #32: `MaskText.ofLines`
- [x] Docs, release notes
- [x] PR #33 squash-merged into `dev` (`5b869a0`)

## Later

- [ ] An entry recorded from msbuild has the same kind of pair (`Recorded.Masks` / `Placed`): a script that edits `Sources` of such an entry and writes it loses the change (not new, 4.0 has it; no script found does it)
- [ ] `Locks.compileAs` of a lock that lists `B[1].cs` when the file is gone: read as a mask, it names nothing and is left out instead of failing
- [ ] `resources` masks in the lock: the same staleness as the sources had
- [ ] A dependency on the masks of `ref`, and on `global.json` (`brief.md`, "Dependencies, as found")
