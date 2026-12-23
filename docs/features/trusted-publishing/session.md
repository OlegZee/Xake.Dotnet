# Session: trusted-publishing

**Merged into `dev` (PR #28, 2026-12-23).** Open: the old API key on nuget.org (`tracker.md`).

Branch `feature/trusted-publishing` from `dev` at `3289ba4` (5.1.0). The first push of 5.1.0 failed
with 403: nuget.org did not accept the stored `NUGET_API_KEY` (set 2026-11-03, last good push
2026-11-21). `publish.yml` now gets a one-hour key through nuget.org's Trusted Publishing, in a
`publish` job separate from `build`. Setup: `docs/devprocess.md`, "Release".

5.1.0 was published this way: nothing of it was on nuget.org yet, so the tag was moved to the merge of
PR #28.

## Next step

`tracker.md`, "Open".
