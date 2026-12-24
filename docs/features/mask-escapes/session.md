# Session: mask-escapes

Branch `bugfix/mask-escapes` from `dev` at `31c9fbd`. Leftovers of the move to Xake's pattern module
(4.0): places that still took a mask for a path, or a path for a mask.

A described compilation's `Sources` are the project folder's real path followed by the description's
mask, and so are the lock's (`$(ProjectRoot)/src/{a,b}/*.cs`): the format is unchanged. Whoever
expands them must escape the folder first (`Described.expandSources`), or its `[1]` reads as a class.

## Next step

`tracker.md`.
