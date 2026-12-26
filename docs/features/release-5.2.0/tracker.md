# Tracker: release-5.2.0

- [x] Release notes 5.2.0, `#r` lines, the guide, `docs/session.md`
- [x] `pack -d VERSION=5.2.0`: nuspec has `FSharp.Core` 8.0.100 and `Xake [5.0.0, 6.0)`; `samples/fullframework.fsx` runs; the
  guide's scripts run as printed

## After the merge

- [ ] Owner: squash-merge into `dev`, tag `v5.2.0`, `master` by `--ff-only`
- [ ] `build.fsc.fsx` on `Xake.Dotnet 5.2.0`, then on `Solution`
- [ ] The consumer's script from the preview to 5.2.0
