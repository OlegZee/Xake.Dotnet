# Tracker: release-5.2.0

- [x] Release notes 5.2.0, `#r` lines, the guide, `docs/session.md`
- [x] `pack -d VERSION=5.2.0`: nuspec has `FSharp.Core` 8.0.100 and `Xake [5.0.0, 6.0)`; `samples/fullframework.fsx` runs; the
  guide's scripts run as printed

## After the merge

- [x] PR #42 squash-merged into `dev` (`0844444`), tag `v5.2.0` on it, on nuget.org 2026-12-26; `master` followed; GitHub release
- [x] `build.fsc.fsx` on `Xake.Dotnet 5.2.0` and `Solution` (`../fsc-solution/`)
- [x] The consumer's script from the preview to 5.2.0
