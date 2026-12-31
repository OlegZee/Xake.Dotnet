# Session: release-5.3.0

Branch `feature/release-5.3.0` from `dev` at `527d1fa`, the commit of `5.3.0-preview.1`. Documentation only: the code is the
preview's.

- 5.3.0 and not 6.0, though it breaks `Solution`: the major follows the engine. The release notes say what breaks in their first lines.
- `#r` lines in the docs and samples name 5.3.0; `build.fsc.fsx` stayed on 5.2.0, with its API, until 5.3.0 was on nuget.org, and
  moved after it (`docs/features/fsc-solution/`).
- The date in the release notes is that of this branch; change it if the release is on another day.

## Next step

Released: tag `v5.3.0` on `278c157`, on nuget.org. Open in `tracker.md`: the consumer's script from the preview to 5.3.0.
