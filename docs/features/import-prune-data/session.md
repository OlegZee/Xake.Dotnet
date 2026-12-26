# Session: import-prune-data

Branch `bugfix/import-prune-data` from `dev` at `3cbb409`. `Import.record` of a project for the SDK's own .NET version
(`net10.0` under SDK 10, `net11.0` under SDK 11) failed with NETSDK1226, in 5.1.0 too.

- The SDK's target `AddPrunePackageReferences` (a restore's) asks which packages a framework includes. For .NET 9 and older
  the list is built in, for .NET 10 and later it is in `sdk/<v>/PrunePackageData/`, except the SDK's own version: that one
  is read from the targeting pack (`data/PackageOverrides.txt`) under `PrunePackageTargetingPackRoots`, by default
  `NetCoreTargetingPackRoot`, which `PacksFrom = NuGet` points at a folder that does not exist.
- The fix: `Import.restoreProps` sets `PrunePackageTargetingPackRoots` to the SDK's `packs/` when
  `NetCoreTargetingPackRoot` names a missing folder. The packs themselves still come from NuGet. The property is in every
  SDK 10 (read in dotnet/sdk at `v10.0.100`, `v10.0.200`, `v10.0.300`).
- Not `AllowMissingPrunePackageData=true`: nothing is pruned then, and the lock gets packages `dotnet build` leaves out.
- The list does not depend on the pack's patch version: the SDK prunes every patch (`x.y.32767`).
- `Project.import` does not hide the packs, so it was not affected.

## Next step

`tracker.md`.
