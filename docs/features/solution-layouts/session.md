# Session: solution-layouts

Branch `feature/solution-layouts` from `dev` at `4da838d`, implemented as `brief.md` says.

- `Solution.project` finds the project of a flat output in an index of the locks (`index`), read once per engine run
  (`ConditionalWeakTable` on `ctx.Engine`, as `Described.cacheOf`): one per process missed a clash that appeared between two runs.
  The index is read without depending on the locks; the target depends on its own lock through `Locks.compile`.
- `owner` decides which solution a referenced project belongs to by the lock that exists: the solution's own first.
- `Solution.paths` finds the owner of a name the same way. When a solution has no description and no lock of a project yet and a
  reference has a lock of that name, the name is the reference's: an `Import.record` over these paths would write there. The docs ask
  for different names.
- `misplaced` compares the recorded output paths with `Outputs`, in `check`, `build` and `deploy`. A generated lock does not say which
  framework of a referenced project it took, so any of them passes.
- An up-to-date flat target does not notice a second project that now builds the same file; `check` and `build` do.
- Satellites of referenced projects are still not placed in a run folder (`../satellites/tracker.md`, "Later").

## Next step

`tracker.md`.
