# Tracker: solution-layouts

- [x] A consumer's script tried on 5.2.0-preview.2; the design (`brief.md`); the owner's decisions
- [x] `(project:*)` optional in `Outputs`, `Solution.project`
- [x] `Settings` as a recipe
- [x] `References`
- [x] `Solution.doc`, `Solution.satellite`, `RunMode`, `check` of the recorded output paths
- [x] The consumer's script tried on a local package: the compiler's output is the same byte for byte
- [x] `Solution.projectOf`, `Solution.paths`; relative paths in the messages
- [x] Tests in `SolutionTests.fs`; `hermetic/lock.md`, the guide, release notes
- [ ] PR #41 merged into `dev`
- [ ] The consumer's script on the next preview

## Later

- [ ] Options of an import in `Solution.lock` (`Properties`, `VersionToken`), when a script needs them
- [ ] `check` warns of a lock whose project is gone from `Projects`
- [ ] Windows; `deps.json` versions through `References`
