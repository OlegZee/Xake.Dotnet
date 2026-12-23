# Tracker: release-5.1.0

## Done

- [x] Test on the published compiler package; `windows-arm64` CI job
- [x] Release notes 5.1.0, `#r` lines, `docs/session.md`, `build.fsc.fsx` on 5.0.0
- [x] `pack -d VERSION=5.1.0`: nuspec has `FSharp.Core` 8.0.100 and `Xake [5.0.0, 6.0)`; `samples/fullframework.fsx` runs

## Open

- [ ] Owner: squash-merge into `dev`, tag `v5.1.0` on that commit, `master` by `--ff-only`
- [ ] After the publish: `build.fsc.fsx` on `Xake.Dotnet 5.1.0` with `FSC_TOOLSET`; new locks
