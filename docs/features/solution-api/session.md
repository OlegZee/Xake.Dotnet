# Session: solution-api

Branch `feature/solution-api` from `dev` at `5b869a0`. Only the design; no code.

- Trap: a record type and a module of one name need `[<CompilationRepresentation(ModuleSuffix)>]`, as `Csc` has.
- Trap: `for` cannot yield rules in `xakeScript`; use `rules (... |> List.collect ...)`.
- `Locks.compile` calls `staleImports` only for `entry.Recorded.IsSome`.

## Next step

The owner's decisions (`brief.md`), then `tracker.md` from the top. PR #34 (the guide) describes today's API and does not
depend on this.
