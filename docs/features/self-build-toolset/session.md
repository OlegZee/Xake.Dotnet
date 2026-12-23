# Session: self-build-toolset

**Merged into `dev` (PR #29, 2026-12-23).** Nothing is open.

Branch `feature/self-build-toolset` from `dev` at `61be67f`. `build.fsc.fsx` runs on
`Xake.Dotnet 5.1.0` with `FSC_TOOLSET` 10.0.403: the same compiler as before (15.2.403), from the
package instead of SDK 10.0.403. `update-locks` changed the four `Compiler` lines and two
fingerprints, nothing else.

Checked on macOS 27 without SDK 10.0.403: `build check` from two empty package folders,
byte-identical assemblies. CI prints the hashes of its own build.

## Next step

None.
