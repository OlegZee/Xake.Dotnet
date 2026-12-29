# Tracker: solution-paths

- [x] The consumer's findings, the owner's decisions of 2026-12-28, a prototype over 5.2.0; the design (`brief.md`)
- [x] The owner's decisions on the design
- [x] The record, `$(name)`, `Configurations`, `publish`
- [x] The consumer's script tried on a local package; the owner: a minimal number of rules (`brief.md`, "One rule")
- [x] `Solution.rules` over a list, one rule; `make`; the field `Satellites`
- [x] `Solution.project` with a configuration, `projects`, `Info`; `path`, `importOptions`
- [x] `check` warns of a lock without a project
- [x] Tests in `SolutionTests.fs`; `hermetic/lock.md` from what a solution is for, the guide, release notes with the table of changes
- [x] The consumer's script on the second local package: one rule instead of seven, the same output
- [x] PR #44 squash-merged into `dev` (`527d1fa`)
- [x] 5.3.0-preview.1; the consumer's script on it, on macOS and Windows (59 imported files, 396 assemblies, 200 satellites: the same bytes)
- [x] The `#r` lines of the docs (`../release-5.3.0/`)
- [ ] After the release: `build.fsc.fsx` on 5.3.0

## Later

- [ ] The folder of a project without its lock: a script that picks projects by their folders depends on every lock (46 package lists of the consumer rerun
  when a lock of another project changes; equal, nothing after them)
- [ ] All projects with their `Info` in one call: a list expression cannot `let!`, so a script loops with a mutable list
- [ ] `EXPLAIN_RULE` prints the whole alternation of the one rule in one line (the engine's)
- [ ] `deps.json` versions through `References`: covered by no real script
