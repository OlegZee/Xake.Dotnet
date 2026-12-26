# Tracker: fsharp-core-import

- [x] Reproduced by a test on SDK 8.0.428, 10.0.405 and 11.0.101: import, then a build of a clean copy
- [x] `Import.recordGlobals`, `Project.import`: `DisableImplicitLibraryPacksFolder=true`
- [x] The SDK's copy already in the package folder is refused, with the folder to delete
- [x] Tests: `an F# project without a version of FSharp.Core builds on a clean machine` (SDK 8, 10, 11; a missing SDK is skipped),
  `the SDK's own FSharp.Core in the package folder is refused` (both imports, the same SDKs)
- [x] Guide, `hermetic/lock.md`, release notes; the workaround and the "Open bug" note removed
- [x] PR #39 squash-merged into `dev` (`3cbb409`)

## Later

- [ ] `Locks.generate` (descriptions) does not look at the source of a package: a description that names the SDK's own version
  of `FSharp.Core` over a package folder with the SDK's copy still records that copy (read in the code, not run)
