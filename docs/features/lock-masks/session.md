# Session: lock-masks

Branch `feature/lock-masks` from `dev` at `5d99def` (PR #32 included). Implemented as `brief.md` says.

- Trap: in `Csc.ofSettings` a local `getFiles = toFileList ...` hid the engine's `getFiles`, so the code read
  as if the fileset were tracked. The name is gone.
- `Sources` are the truth, `Masks` a stamp that is void once they change: ask `Masks`, never the field.
- `Sources` in memory are always files for a composed block; masks are lines of `Sources` only in the lock
  file, and in an entry read from it (a description's compilation keeps masks in `Sources`, as before).

## Next step

`tracker.md`.
