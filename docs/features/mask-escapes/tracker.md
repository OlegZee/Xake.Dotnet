# Tracker: mask-escapes

- [x] Reproduced on 5.1.0: `{a,b}` in a C# description with a lock gives an empty assembly; a checkout under `(x86)` fails with XP003
- [x] `MaskText.isWild`, `MaskText.escapeShared`, `Described.expandSources`: classes and braces are wildcards, the project folder's path is literal
- [x] `filesOf` (`Csc.describedSettings`, `Fsc.describedSettings`, `Described`), `Locks.generate`'s `refFiles`: real paths through `PatternAst.escapePath`
- [x] `Locks.versionIn`, `Locks.versionFor`: a root in a version mask expanded in mask spelling
- [x] Tests: `braces and classes in sources, under any project root`, `a version mask may start with a script root` (both with a folder `(x86)[1]`); release notes
- [x] PR #32 squash-merged into `dev` (`5d99def`)

## Later

- [ ] An escape in a description's own mask (`Gen \(x86\)/*.cs`) composed with `project` and a lock: `Described.plan` and `Lock.format` turn `\` into `/` (read in the code, not run). `Import.record` locks are not affected: their masks go through `Roots.tokenizeMask`
