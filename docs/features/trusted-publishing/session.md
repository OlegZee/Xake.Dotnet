# Session: trusted-publishing

Branch `feature/trusted-publishing` from `dev` at `3289ba4` (5.1.0). The first push of 5.1.0 failed
with 403: nuget.org did not accept the stored `NUGET_API_KEY` (set 2026-11-03, last good push
2026-11-21). `publish.yml` now gets a one-hour key through nuget.org's Trusted Publishing, in a
`publish` job separate from `build`. Setup: `docs/devprocess.md`, "Release".

The tag `v5.1.0` runs the old workflow, so 5.1.0 itself still needs a valid `NUGET_API_KEY`.

## Next step

`tracker.md`, "Open".
