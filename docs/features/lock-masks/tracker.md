# Tracker: lock-masks

- [x] Problem reproduced on 5.1.0 (with a lock and without one)
- [x] Design and the owner's decisions: `brief.md`
- [x] Dependencies: `Impl.trackedFiles` (`src`), `Impl.trackResources`, the lock in the build that records it (`Lock.buildWith`)
- [x] `SourceMasks` in `Csc`, `Fsc` (`Impl.sourceMasks`); `Lock.format`, `diff`, `buildWith`; `Lock.expandMasks` for a lock compiled alone
- [x] Tests: `LockMaskTests.fs`, in the folders `plain` and `Foo (x86)[1]`
- [x] Docs, release notes
- [ ] Owner: review, squash-merge

## Later

- [ ] `resources` masks in the lock: the same staleness as the sources had
- [ ] A dependency on the masks of `ref`, and on `global.json` (`brief.md`, "Dependencies, as found")
