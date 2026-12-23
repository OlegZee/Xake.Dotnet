# Tracker: release-5.1.0

## Done

- [x] Test on the published compiler package; `windows-arm64` CI job
- [x] Release notes 5.1.0, `#r` lines, `docs/session.md`, `build.fsc.fsx` on 5.0.0
- [x] `pack -d VERSION=5.1.0`: nuspec has `FSharp.Core` 8.0.100 and `Xake [5.0.0, 6.0)`; `samples/fullframework.fsx` runs

## After the merge

- [x] Owner: PR #27 squash-merged into `dev` (`3289ba4`), `master` by `--ff-only`; the tag `v5.1.0` is on the merge of PR #28 (`61be67f`): the first push failed (`docs/features/trusted-publishing/`)
- [x] After the publish: `build.fsc.fsx` on `Xake.Dotnet 5.1.0` with `FSC_TOOLSET`; new locks (PR #29, `d450802`)
