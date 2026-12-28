# Session: solution-paths

Branch `feature/solution-paths` from `dev` at `3a13974`, implemented as `brief.md` says.

- The text between the names of a path is escaped for a mask (`maskOf`), a comma too (`[,]`: it stands in an alternation).
- `rules` makes one rule of an alternation without groups; `make` finds the solution by the masks with groups (`groupedKinds`). Specificity of an alternation is that
  of its longest alternative and does not grow with their number, so a rule of the script over a named file wins.
- `make` asks who builds the file only where the path does not name the project. Two solutions may fit a path; one counts if it has the lock.
- `SolutionProject` and its `Info` are classes in the namespace, not records: records there would take over the inference of `x.Name` in scripts.
- `Info.Folder` is that of the project file the lock names, so it follows a moved root; a generated lock names none, there it is the description's.
- What is read of a solution is kept per engine run (`Known`), by the masks and roots.
- `build.fsc.fsx` stays on 5.2.0, with its API, until a release.

## Next step

`tracker.md`.
