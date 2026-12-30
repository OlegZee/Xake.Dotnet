# Tracker: release-5.3.0

- [x] Release notes 5.3.0, `#r` lines, the guide, `docs/session.md`
- [x] `pack -d VERSION=5.3.0`: nuspec has `FSharp.Core` 8.0.100 and `Xake [5.0.0, 6.0)`; `samples/fullframework.fsx` runs; the
  guide's scripts and the examples of `hermetic/lock.md` run as printed

## After the merge

- [x] Owner: squash-merge into `dev`, tag `v5.3.0`, `master` by `--ff-only`, a GitHub release
- [x] `build.fsc.fsx` on 5.3.0 (`docs/features/fsc-solution/`)
- [ ] The consumer's script from the preview to 5.3.0
