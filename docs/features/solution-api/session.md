# Session: solution-api

Branch `feature/solution-api` over `bugfix/lock-declared-version` (PR #35). Implemented as `brief.md` says.

- Trap: a record type and a module of one name need `[<CompilationRepresentation(ModuleSuffix)>]`, as `Csc` has.
- Trap: `for` cannot yield rules in `xakeScript`; use `rules (... |> List.collect ...)`.
- The description's place names the folder of the generated sources (`ProjectPlan.generatedKey`): without a written
  description it still has to be unique per lock.

## Next step

`tracker.md`.
