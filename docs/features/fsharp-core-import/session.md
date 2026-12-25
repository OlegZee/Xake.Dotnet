# Session: fsharp-core-import

Branch `bugfix/fsharp-core-import` from `dev` at `0e115fd`. An F# project without a version for `FSharp.Core` was locked
with the package of the SDK's `FSharp/library-packs/`; nuget.org has another file under that version, so a clean
machine failed with `expected sha512`.

- `Project.noLibraryPacks` (`DisableImplicitLibraryPacksFolder=true`) is a global property of both imports:
  `Import.recordGlobals` and `Project.import`. The script's own value in `Properties` wins.
- The property alone is not enough: NuGet keeps a copy that is in the package folder already. `.nupkg.metadata` names the
  `source` of a package, so `Nuget.fromLibraryPacks` finds such a copy and `Project.libraryPacksProblems` refuses it.
  Nothing is deleted: the folder may be the machine's cache.
- A version the feed does not have: NU1102 when there is no higher one, else NU1603 and the next higher one (tried with
  `dotnet restore`, SDK 11).
- A test that compares an import with `dotnet build` has to give both the same package folder: `~/.nuget/packages`
  usually holds the SDK's copy (`FsprojImportTests`). A `~testout~` folder of an older checkout may hold it too: delete it.

## Next step

`tracker.md`.
