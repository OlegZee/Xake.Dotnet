# Tracker: fsc-solution

- [x] `build.fsc.fsx` on 5.2.0 and `Solution`; locks and fingerprints
- [x] Tried in a clone: a changed description, a changed project file, `import`, `update-locks`, `bump-base`, `test`
- [x] `devprocess.md`, `hermetic/workflows.md`, `docs/session.md`
- [x] PR #43 squash-merged into `dev` (`3a13974`)
- [x] 5.3.0: the new API of `Solution`; `build check` passes, locks and fingerprints unchanged, the same bytes in `out/Release` (PR #46)

## Later

- [ ] The self-build stamps no assembly version: the descriptions have none
