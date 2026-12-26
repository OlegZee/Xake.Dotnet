# Tracker: solution-layouts

- [x] A consumer's script tried on 5.2.0-preview.2; the design (`brief.md`); the owner's decisions
- [x] `(project:*)` optional in `Outputs`, `Solution.project`
- [x] `Settings` as a recipe
- [x] `References`
- [x] `Solution.doc`, `Solution.satellite`, `RunMode`, `check` of the recorded output paths
- [x] The consumer's script tried on a local package: the compiler's output is the same byte for byte
- [x] `Solution.projectOf`, `Solution.paths`; relative paths in the messages
- [x] Tests in `SolutionTests.fs`; `hermetic/lock.md`, the guide, release notes
- [x] PR #41 squash-merged into `dev` (`d08248c`)
- [x] The consumer's script moved on 5.2.0-preview.3: the same compiler output on macOS, the same imported locks on Windows

## Later

- [ ] Options of an import in `Solution.lock` (`Properties`, `VersionToken`), when a script needs them
- [ ] `check` warns of a lock whose project is gone from `Projects`
- [ ] `deps.json` versions through `References`: covered by no real script
- [ ] The docs show how to make the patterns from a script's own path functions, for a script that needs paths outside a recipe
