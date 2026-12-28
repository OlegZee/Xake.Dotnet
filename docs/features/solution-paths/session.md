# Session: solution-paths

Branch `feature/solution-paths` from `dev` at `3a13974`, implemented as `brief.md` says.

- A path is turned into a rule pattern first (`maskOf`, remembered by text and configurations) and filled in by
  `PatternAst.formatMatches`, so one text gives both, and `\(` is a literal parenthesis in both.
- A group of the script's own (`(brand:{a,b})`) passes `patterns` alone; everywhere else it fails, as filling it in would give an empty string.
- `compile` and the other recipes find their project without reading `Projects` (`targetAt`); `Solution.target` reads more, for the script.
- `Project.Folder` is that of the project file the lock names, so it follows a moved root; a generated lock names none, there it is the description's.
- What is read of a solution is kept per engine run (`Known`), by the masks and roots.
- `build.fsc.fsx` stays on 5.2.0, with its API, until a release.

## Next step

`tracker.md`.
