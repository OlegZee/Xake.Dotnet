namespace Xake.Dotnet

open System.IO

open Xake
open Xake.Tasks

/// The settings of the `fsc {}` task. Auto-opened, so `open Xake.Dotnet` exposes
/// `FscSettingsType`/`FscSettings` exactly as the 3.3 API did.
[<AutoOpen>]
module FscTypes =

    /// <summary>
    /// Fsc (F# compiler) task settings.
    /// </summary>
    type FscSettingsType = {
        /// Limits which platforms this code can run on. Not passed to fsc (it never was).
        Platform: TargetPlatform
        /// Specifies the format of the output file.
        Target: TargetType
        /// Specifies the output file name (default: the target of the rule).
        Out: File option
        /// Source files, in compile order.
        Src: Fileset
        /// References metadata from the specified assembly files.
        Ref: Fileset
        /// Assemblies looked up in the target framework's reference assemblies.
        RefGlobal: string list
        /// Embeds the specified resource.
        Resources: ResourceFileset list
        /// Defines conditional compilation symbols.
        Define: string list
        /// Target .NET framework; optional: `NETFX-TARGET` when not set, else the .NET framework
        /// of the SDK the build runs on (`net10.0` for SDK 10.0.x).
        TargetFramework: string
        /// Use a specific F# compiler version (the Windows registry provider only).
        FscVersion: string option
        /// Compiler package (`toolset`): `<version>` of `Xake.FSharp.Compiler`, or
        /// `<id>/<version>` of another package of that shape (`tools/fsharp/fsc.dll`, the
        /// SDK's `FSharp/` folder unchanged); `10.0.405` is its newest revision, `10.0.405.1`
        /// (or `10.0.405.0`) exactly that one. The compiler comes from the package folder instead
        /// of the SDK. `None` inherits the script variable `FSC_TOOLSET`; unset or empty: the
        /// SDK's `fsc.dll`.
        Toolset: string option
        /// Xml documentation file to produce alongside the assembly.
        Doc: File option
        /// Custom command-line arguments
        CommandArgs: string list
        /// Build fails on compile error.
        FailOnError: bool
        /// Do not reference the default CLI assemblies. Always in effect: the target
        /// framework's reference assemblies are passed explicitly.
        NoFramework: bool

        /// Generate tailcalls where possible (`--tailcalls-` when false).
        Tailcalls: bool
        /// A project description (`xake.project.json`, relative to the project root) the
        /// compilation is composed from (`fsc { project "path" }`, `ProjectPlan`); the settings
        /// given explicitly win. `None`: the settings alone.
        Project: string option
        /// A resource of the script and the units one compile takes: the launch of the
        /// compiler acquires it (`FscRunOptions.Throttle`) in place of the `FSC_JOBS` limit.
        /// `None` (the default): `FSC_JOBS`.
        Throttle: (Resource * int) option
    } with static member Default = {
            Platform = AnyCpu
            Target = Auto
            Out = None
            Src = Fileset.Empty
            Ref = Fileset.Empty
            RefGlobal = []
            Resources = []
            Define = []
            TargetFramework = null
            FscVersion = None
            Toolset = None
            Doc = None
            CommandArgs = []
            FailOnError = true
            NoFramework = false
            Tailcalls = true
            Project = None
            Throttle = None
        }

    /// <summary>
    /// Default settings for the Fsc task, so that you could only override required settings.
    /// </summary>
    let FscSettings = FscSettingsType.Default

    /// What the fsc runner needs, as opposed to what is being compiled. fsc's own type: there
    /// is no compiler server, so nothing here would be ignored. Its labels overlap
    /// `RunOptions`', so it requires qualified construction (`{ FscRunOptions.FailOnError =
    /// ... }`); `{ FscRunOptions.Default with ... }` needs none.
    [<RequireQualifiedAccess>]
    type FscRunOptions = {
        /// Build fails on compile error.
        FailOnError: bool
        /// Path to the fsc executable, overriding the compiler the compilation names; it is
        /// run directly (not through `dotnet`).
        FscPath: string option
        /// Environment variables the compiler process is started with: the framework's
        /// (`DotNetFwk.FrameworkInfo.EnvVars`), empty on the SDK path. `Fsc.runOptions`
        /// fills it for composed settings.
        Environment: (string * string) list
        /// A resource the script supplies and the units one compile takes; when set, the
        /// compiler's launch runs under `withResource resource units` in place of the
        /// `FSC_JOBS`/`XAKE_FSC_JOBS` limit, which is then not read (see `RunOptions.Throttle`).
        /// `None` (the default): the `FSC_JOBS` limit.
        Throttle: (Resource * int) option
    } with static member Default = {
            FscRunOptions.FailOnError = true
            FscRunOptions.FscPath = None
            FscRunOptions.Environment = []
            FscRunOptions.Throttle = None
        }

/// The section markers of `Fsc.Options` and the way back to the flat command line.
module internal FscSections =
    let sourcesMarker = "@Sources"
    let referencesMarker = "@References"
    let definesMarker = "@Defines"

    let isMarker (option: string) =
        option = sourcesMarker || option = referencesMarker || option = definesMarker

    let args (options: string list) (defines: string list) (sources: string list) (references: Reference list) =
        options |> List.collect (fun option ->
            if option = sourcesMarker then sources
            elif option = referencesMarker then references |> List.map (fun r -> "-r:" + r.Path)
            elif option = definesMarker then defines |> List.map (fun d -> "--define:" + d)
            else [ option ])

/// <summary>
/// A resolved F# compilation: exactly what the compiler is handed, the twin of `Csc` in fsc's
/// own argument dialect (`FscArgs`). `Options` holds every argument that is not a source,
/// reference or define, in the original order and spelling (`--optimize+`, `-o:...`), with a
/// marker -- `"@Sources"`, `"@References"`, `"@Defines"` -- at the position each section
/// occupied; `Args` rebuilds the command line, references as `-r:path` and defines as
/// `--define:X`, one per switch. The source order is the F# compile order. fsc has no
/// analyzers: `Dependencies.Analyzers` is always empty.
///
/// Obtained from `fsc { ...; resolve }` (or `Fsc.ofSettings`) or built by hand (`Fsc.ofArgs`).
/// The labels are the same as `Csc`'s, so the record requires qualified construction
/// (`{ Fsc.Name = ... }`) and never shadows `Csc` in a record expression.
/// </summary>
[<RequireQualifiedAccess>]
type Fsc = {
    /// AssemblyName
    Name: string
    /// The target framework this compilation is for (`netstandard2.0`, `net472`, ...)
    Framework: string
    /// The compiler's working directory, and what relative arguments were resolved against
    Directory: string
    /// Every switch that is not a reference or define, paths absolute, with the three section
    /// markers in place
    Options: string list
    /// Conditional compilation symbols, one per `--define:`
    Defines: string list
    /// Source files, absolute, in compile order
    Sources: string list
    /// The masks the sources were read from, as `Csc.SourceMasks`
    SourceMasks: SourceMasks option
    /// Inputs generated ahead of the compile, by path, with their content; the runner writes
    /// each back when it is missing or differs
    Generated: (string * string) list
    /// `.resx` files this compilation embeds: (resx path, `.resources` output path), both
    /// absolute; the runner compiles the output whenever it is missing
    Resources: (string * string) list
    /// The `<output>.runtimeconfig.json` the rule declares as a target next to the output
    /// (absolute), `None` when it declares none; the runner writes it after a successful
    /// compile, with the content `dotnet build` writes for `Framework`
    RuntimeConfig: string option
    Dependencies: Dependencies
} with
    /// The exact command line, paths absolute (rebuilt from `Options` and the sections)
    member this.Args =
        FscSections.args this.Options this.Defines this.Sources this.Dependencies.References
    /// The masks `Sources` stand for, as `Csc.Masks`; `[]` for a list of files, whose order is the
    /// script's
    member this.Masks = SourceMasks.For this.SourceMasks this.Sources this.Generated
    /// The `--out:`/`-o:` path, if the options carry one
    member this.Output = FscArgs.switchValues "out" this.Options |> List.tryHead

/// Resolving and running an `Fsc`.
[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module Fsc =

    /// Whether an `Options` element is one of the three section markers.
    let isMarker (option: string) = FscSections.isMarker option

    /// Factors a command line into the structured form: every `-r:`/`--reference:` into the
    /// references, every `--define:`/`-d:` into `Defines`, every source into `Sources` (one
    /// marker at the first of each kind). Everything else stays in `Options`, in order and as
    /// spelled. `Args` writes references back as `-r:` and defines as `--define:`, the
    /// spelling msbuild uses. `Name`, `Framework`, `Directory`, `Generated` and `Resources`
    /// are empty (the caller knows them), every hash is empty, and the compiler is an empty
    /// `fsc` entry.
    let ofArgs (args: string list) : Fsc =
        let options = ResizeArray<string>()
        let defines = ResizeArray<string>()
        let sources = ResizeArray<string>()
        let references = ResizeArray<Reference>()
        let marker (m: string) = if not (options.Contains m) then options.Add m
        for arg in args do
            match FscArgs.parse arg with
            | FscArgs.Source path ->
                marker FscSections.sourcesMarker
                sources.Add path
            | FscArgs.Switch (_, name, value) ->
                match FscArgs.canonical name with
                | "reference" when value <> "" ->
                    marker FscSections.referencesMarker
                    references.Add { Path = value; Sha256 = ""; Alias = "" }
                | "define" when value <> "" ->
                    marker FscSections.definesMarker
                    defines.Add value
                | _ -> options.Add arg
        { Fsc.Name = ""
          Fsc.Framework = ""
          Fsc.Directory = ""
          Fsc.Options = List.ofSeq options
          Fsc.Defines = List.ofSeq defines
          Fsc.Sources = List.ofSeq sources
          Fsc.SourceMasks = None
          Fsc.Generated = []
          Fsc.Resources = []
          Fsc.RuntimeConfig = None
          Fsc.Dependencies =
            { Compiler = { Tool = "fsc"; Path = ""; Sha256 = ""; Version = "" }
              References = List.ofSeq references
              Analyzers = [] } }

    /// The flat command line back from the structure (`f.Args`).
    let args (f: Fsc) : string list = f.Args

    /// Fills `Sha256` for every reference and for the compiler (its `Version` too, when
    /// empty), from what is on disk right now; leaves `""` where the file does not exist.
    let rehash (f: Fsc) : Fsc =
        let compiler = f.Dependencies.Compiler
        { f with
            Fsc.Dependencies =
                { f.Dependencies with
                    References = f.Dependencies.References |> List.map (fun r -> { r with Sha256 = Csc.sha256 r.Path })
                    Compiler =
                        { compiler with
                            Sha256 = Csc.sha256 compiler.Path
                            Version = if compiler.Version = "" then Csc.compilerVersion compiler.Path else compiler.Version } } }

    /// Rewrites every path the options, sources, references, generated files and resources
    /// carry, through `f`. A rewritten reference loses its hash. Section markers are left
    /// alone.
    let mapPaths (f: string -> string) (c: Fsc) : Fsc =
        let rewriteReference (r: Reference) =
            let path = f r.Path
            if path = r.Path then r else { r with Path = path; Sha256 = "" }
        { c with
            Fsc.Options = c.Options |> List.map (fun o -> if isMarker o then o else FscArgs.parse o |> FscArgs.mapPaths f |> FscArgs.format)
            Fsc.Sources = c.Sources |> List.map f
            Fsc.Generated = c.Generated |> List.map (fun (path, content) -> f path, content)
            Fsc.Resources = c.Resources |> List.map (fun (resx, resources) -> f resx, f resources)
            Fsc.RuntimeConfig = c.RuntimeConfig |> Option.map f
            Fsc.Dependencies =
                { c.Dependencies with References = c.Dependencies.References |> List.map rewriteReference } }

    /// Applies `f` to every piece of text that may embed a value rather than name a file:
    /// `Generated` content, `Options`, `Defines`.
    let mapText (f: string -> string) (c: Fsc) : Fsc =
        { c with
            Fsc.Generated = c.Generated |> List.map (fun (path, content) -> path, f content)
            Fsc.Options = c.Options |> List.map f
            Fsc.Defines = c.Defines |> List.map f }

    /// Every path a compilation names, with its role, for `HermeticMode.check`: the compiler,
    /// the references, then the rest -- sources and every other input switch, outputs
    /// (`--out:`, `--doc:`), generated files, `.resx` resources and their `.resources`, the
    /// runtimeconfig. Each path once, in its first role.
    let hermeticInputs (f: Fsc) : HermeticMode.Input list =
        let args = f.Args
        [ yield { HermeticMode.Role = HermeticMode.Compiler f.Dependencies.Compiler.Tool; HermeticMode.Path = f.Dependencies.Compiler.Path }
          for r in f.Dependencies.References do yield { HermeticMode.Role = HermeticMode.Reference; HermeticMode.Path = r.Path }
          for a in f.Dependencies.Analyzers do yield { HermeticMode.Role = HermeticMode.Analyzer; HermeticMode.Path = a.Path }
          for p in f.Sources @ FscArgs.inputs args @ FscArgs.outputs args do
              yield { HermeticMode.Role = HermeticMode.Other; HermeticMode.Path = p }
          for (p, _) in f.Generated do yield { HermeticMode.Role = HermeticMode.Other; HermeticMode.Path = p }
          for (resx, resources) in f.Resources do
              yield { HermeticMode.Role = HermeticMode.Other; HermeticMode.Path = resx }
              yield { HermeticMode.Role = HermeticMode.Other; HermeticMode.Path = resources }
          for p in Option.toList f.RuntimeConfig do yield { HermeticMode.Role = HermeticMode.Other; HermeticMode.Path = p } ]
        |> List.distinctBy (fun i -> i.Path)

    /// The package `toolset "<version>"` names: the F# compiler of an SDK, repackaged unchanged
    /// (the SDK's `FSharp/` folder under `tools/fsharp/`).
    let toolsetPackageId = "Xake.FSharp.Compiler"

    /// The version part of a `toolset` spec.
    type ToolsetVersion =
        /// `<major>.<minor>.<patch>`: the newest published revision (`<v>` or `<v>.<n>`)
        | LatestRevision of string
        /// A four-part or prerelease version, normalized as NuGet names its folder
        /// (`10.0.405.0` -> `10.0.405`): exactly that one
        | Exact of string

    /// `<id>/<version>`, or a bare `<version>` of `toolsetPackageId`. A three-part numeric
    /// version floats to its newest revision (a compiler package's revision only fixes the
    /// packaging: its `tools/fsharp/` is the same in every revision); four parts, or a
    /// prerelease, name one version exactly.
    let parseToolset (spec: string) : string * ToolsetVersion =
        let id, version =
            match spec.Trim().Split '/' with
            | [| id; v |] when id.Trim() <> "" && v.Trim() <> "" -> id.Trim(), v.Trim()
            | [| v |] when v <> "" -> toolsetPackageId, v
            | _ -> failwithf "fsc toolset '%s': expected <version> or <package id>/<version>" spec
        let parts = version.Split '.'
        let numeric = parts |> Array.forall (fun p -> p <> "" && p |> Seq.forall System.Char.IsDigit)
        if numeric && parts.Length = 3 then id, LatestRevision (DotNetFwk.normalizeVersion version)
        else id, Exact (DotNetFwk.normalizeVersion version)

    /// `tools/fsharp/fsc.dll` of the toolset package `spec` names (`parseToolset`), fetching the
    /// package into the build's package folder when it is not there: `DotNetFwk.restorePackage`
    /// for an exact version, `DotNetFwk.restoreLatestRevision` for a bare one.
    let private restoreToolsetCompiler (spec: string) =
        recipe {
            let packageId, version = parseToolset spec
            let! version, dir =
                match version with
                | Exact v -> recipe { let! dir = DotNetFwk.restorePackage None packageId v in return v, dir }
                | LatestRevision v -> DotNetFwk.restoreLatestRevision None packageId v
            let dll = dir </> "tools" </> "fsharp" </> "fsc.dll"
            if not (File.Exists dll) then
                failwithf "fsc toolset %s %s: the package folder %s has no compiler at %s (not a compiler package, or a partial restore? delete the folder and rebuild)" packageId version dir dll
            return dll
        }

    /// <summary>
    /// Composes an `Fsc` from the settings at recipe time, without running the compiler (what
    /// `fsc { ...; resolve }` returns). The argument list, in order: `--nologo`, `--target:`,
    /// `--noframework`, `--targetprofile:netstandard` (netstandard) or `--targetprofile:netcore`
    /// (.NET), `--tailcalls-` (when `Tailcalls` is off), `--out:`, `--doc:`, one `--define:` per
    /// symbol, the sources, `-r:` per reference, the default `FSharp.Core.dll` (when no
    /// reference is an `FSharp.Core.dll`), the framework's references (the whole targeting pack
    /// for .NET; `netstandard.dll` for netstandard; `mscorlib.dll` and a forwarding
    /// `netstandard.dll` facade for .NET Framework, `DotNetFwk.netstandardFacadeReference`,
    /// unless a reference is a `netstandard.dll`; then `RefGlobal`), `--resource:path,name`,
    /// `CommandArgs`. Always the `--` form, on every OS. The list goes through `ofArgs` and the
    /// same round-trip check as `Csc.ofSettings`.
    ///
    /// The target framework is `targetfwk`, else `NETFX-TARGET`, else the SDK's own .NET
    /// framework (`net10.0` for SDK 10.0.x). The default `FSharp.Core` is the `FSharp.Core`
    /// package at `FSHARP_CORE_VERSION`, else `DotNetFwk.fsharpCoreVersion`, for netstandard
    /// and .NET Framework (`DotNetFwk.fsharpCoreReference`); for .NET, the same package
    /// (`lib/netstandard2.1`) when `FSHARP_CORE_VERSION` is set or a toolset names the
    /// compiler, else the SDK's own (next to `fsc.dll`). Every reference, the defaulted ones
    /// included, is recorded like any other. The compiler is `tools/fsharp/fsc.dll` of the
    /// `toolset` package (else `FSC_TOOLSET`); without one, the SDK's
    /// `fsc.dll` (`DotNetFwk.fscCompiler`);
    /// on the other providers, `FscTool` with `fscver`/`FSCVER`. A `.resx` resource becomes
    /// a permanent `(resx, .resources)` pair under `obj/xake/<name>/`, as for csc. With no
    /// `Out`, the output is the target of the rule this runs in.
    ///
    /// Under `HERMETIC=on` it ends with `HermeticMode.enforce` over `hermeticInputs`: fsc's
    /// compiler may lie under the SDK only when `global.json` pins that SDK exactly.
    /// </summary>
    let private composeSettings (settings: FscSettingsType) : Recipe<ExecContext, Fsc> =
        recipe {
            let! options = getCtxOptions()

            // the output is the first of the rule's targets that is not a runtimeconfig, as
            // for csc
            let! ctx = getCtx()
            let targetFiles = Impl.fileTargets ctx.Targets
            let! outFile =
                match settings.Out with
                | Some out -> recipe.Return out
                | None ->
                    match targetFiles |> List.filter (Impl.isRuntimeConfig >> not) with
                    | file :: _ -> recipe.Return file
                    | [] -> getTargetFile()

            do! Impl.trackResources settings.Resources
            let resNames = settings.Resources |> List.collect (Impl.collectResInfo options.ProjectRoot)
            let isResx (_, file: File) = file |> File.getFileName |> Impl.endsWith ".resx"
            let resxEntries, plainEntries = resNames |> List.partition isResx

            let assemblyName = Path.GetFileNameWithoutExtension outFile.Name
            let resxResources =
                resxEntries
                |> List.map (fun (resname, file) ->
                    let manifestName = Path.ChangeExtension(resname, ".resources")
                    let resourcesPath =
                        (options.ProjectRoot </> "obj" </> "xake" </> assemblyName </> manifestName).Replace('\\', '/')
                    manifestName, File.getSysFileName file, resourcesPath)

            let resArgs =
                (plainEntries |> List.map (fun (name, file: File) -> name, File.getSysFileName file))
                @ (resxResources |> List.map (fun (manifestName, _, resourcesPath) -> manifestName, resourcesPath))
            let resources = resxResources |> List.map (fun (_, resx, resourcesPath) -> resx, resourcesPath)

            let! (Filelist src) = Impl.trackedFiles settings.Src
            let (Filelist refs) = settings.Ref |> toFileList options.ProjectRoot

            let! targetFramework, fwkInfo = Csc.frameworkFor settings.TargetFramework
            match DotNetFwk.sdkProbeWarning options.ProjectRoot with
            | Some warning -> do! trace Warning "%s" warning
            | None -> ()

            let! targetFwkInfo =
                match targetFramework with
                | null ->
                    failwithf "'%s': fsc needs a target framework: set targetfwk in the fsc block or the NETFX-TARGET script variable (e.g. targetfwk \"netstandard2.0\"); the SDK's own framework could not be determined" assemblyName
                | tgt -> DotNetFwk.resolveFramework (Some tgt)

            // netstandard is a profile rather than a framework version: its whole surface
            // lives in netstandard.dll, and fsc has to be told about it explicitly. .NET
            // (net5.0 and later) is the `netcore` profile, referenced as a whole targeting pack.
            // Everything else is .NET Framework.
            let isNetstandard = targetFramework.StartsWith ("netstandard", System.StringComparison.OrdinalIgnoreCase)
            let isNetcore = Option.isSome (DotNetFwk.netcoreMoniker targetFramework)
            let isNetFramework = not isNetstandard && not isNetcore
            let fileNamed name (path: string) =
                System.String.Equals (Path.GetFileName path, name, System.StringComparison.OrdinalIgnoreCase)
            let refsNamed name = refs |> List.exists (fun f -> fileNamed name (File.getSysFileName f))
            // FSharp.Core (any of them: the SDK's, the package's netstandard builds) references
            // netstandard 2.0.0.0, which .NET Framework reference assemblies below 4.7.1 lack:
            // a forwarding facade makes it resolve, unless the settings reference one
            // themselves -- the framework's own, else the Microsoft.NET.Build.Extensions package's
            let! facade =
                if isNetFramework && List.isEmpty (DotNetFwk.frameworkReferences targetFwkInfo) && not (refsNamed "netstandard.dll") then
                    recipe {
                        let! dll = DotNetFwk.netstandardFacadeReference targetFwkInfo
                        return [ dll ]
                    }
                else recipe { return [] }
            let globalRefs =
                let lookup = DotNetFwk.locateAssembly targetFwkInfo
                let frameworkRefs =
                    match DotNetFwk.frameworkReferences targetFwkInfo with
                    | [] when isNetstandard -> [ lookup "netstandard.dll" ]
                    | [] -> lookup "mscorlib.dll" :: facade
                    | all -> all
                frameworkRefs @ (settings.RefGlobal |> List.map lookup |> List.filter (fun r -> not (List.contains r frameworkRefs)))

            // `toolset` (else `FSC_TOOLSET`, read only when the block names none): the compiler
            // from a package (`toolsetCompiler`); references and env vars still come from the
            // targeted framework
            let! toolset =
                match settings.Toolset with
                | Some _ -> recipe { return settings.Toolset }
                | None ->
                    recipe {
                        let! var = getVar "FSC_TOOLSET"
                        return var |> Option.map (fun v -> v.Trim()) |> Option.filter ((<>) "")
                    }
            let! toolsetCompiler =
                match toolset with
                | None -> recipe { return None }
                | Some spec ->
                    recipe {
                        let! dll = restoreToolsetCompiler spec
                        return Some dll
                    }

            // FSharp.Core unless the settings reference one: for .NET the SDK's own (next to its
            // fsc.dll, the version the compiler is built with and what `dotnet build` picks by
            // default) unless FSHARP_CORE_VERSION is set or a toolset names the compiler; for
            // netstandard and .NET Framework, for .NET with FSHARP_CORE_VERSION set, and for .NET
            // with a toolset, the FSharp.Core package at a pinned version
            // (`DotNetFwk.fsharpCoreReference`), restored into the build's package folder. Not the
            // toolset package's `tools/fsharp/FSharp.Core.dll`: fsc copies the referenced
            // FSharp.Core next to the output, and that one is ReadyToRun for the platform the
            // package was cut from (linux-x64), which another platform's runtime refuses to load
            let hasFSharpCore =
                refsNamed "FSharp.Core.dll" || (globalRefs |> List.exists (fileNamed "FSharp.Core.dll"))
            let! fsharpCoreVar =
                if hasFSharpCore || not isNetcore then recipe { return None }
                else
                    recipe {
                        let! v = getVar "FSHARP_CORE_VERSION"
                        return v |> Option.map (fun s -> s.Trim()) |> Option.filter ((<>) "")
                    }
            let! defaultFSharpCore =
                if hasFSharpCore then recipe { return [] }
                elif isNetcore && Option.isNone fsharpCoreVar && Option.isNone toolsetCompiler then
                    recipe { return DotNetFwk.sdkFSharpCore targetFwkInfo |> Option.toList }
                else
                    recipe {
                        let! dll = DotNetFwk.fsharpCoreReference targetFramework
                        return [ dll ]
                    }

            let runtimeConfig, targetType = Impl.declaredRuntimeConfig targetFiles outFile targetFramework settings.Target
            let args =
                seq {
                    yield "--nologo"
                    yield "--target:" + Impl.targetStr outFile.Name targetType
                    // the framework's references are passed explicitly, below
                    yield "--noframework"
                    if isNetstandard then
                        yield "--targetprofile:netstandard"
                    elif isNetcore then
                        yield "--targetprofile:netcore"
                    if not settings.Tailcalls then
                        yield "--tailcalls-"
                    yield "--out:" + File.getSysFileName outFile
                    match settings.Doc with
                    | Some doc -> yield "--doc:" + File.getSysFileName doc
                    | None -> ()
                    // one symbol per switch: fsc, unlike csc, takes '--define:A;B' as a
                    // single (and useless) symbol named "A;B"
                    yield! settings.Define |> List.map (fun symbol -> "--define:" + symbol)
                    yield! src |> List.map File.getSysFileName
                    yield! refs |> List.map (fun f -> "-r:" + File.getSysFileName f)
                    yield! defaultFSharpCore |> List.map ((+) "-r:")
                    yield! globalRefs |> List.map ((+) "-r:")
                    yield! resArgs |> List.map (fun (name, path) -> sprintf "--resource:%s,%s" path name)
                    yield! settings.CommandArgs
                } |> List.ofSeq

            // the SDK's fsc.dll is what gets recorded and hashed; `fscver`/`FSCVER` matter
            // only to the other providers (the registry's fsc.exe), so the variable is read
            // -- and becomes a dependency -- only there
            let! compilerPath =
                match toolsetCompiler, DotNetFwk.fscCompiler fwkInfo with
                | Some dll, _ -> recipe { return dll }
                | None, Some dll -> recipe { return dll }
                | None, None ->
                    recipe {
                        let! fscVer = getVar "FSCVER"
                        match fwkInfo.FscTool ([settings.FscVersion; fscVer] |> Impl.coalesce) with
                        | Some tool -> return tool
                        | None -> return failwithf "'%s': F# compiler not found (framework '%s')" assemblyName fwkInfo.Version
                    }

            let composed = ofArgs args
            let f =
                { composed with
                    Fsc.Name = assemblyName
                    Fsc.Framework = targetFramework
                    Fsc.Directory = options.ProjectRoot
                    Fsc.SourceMasks = SourceMasks.Of (Impl.sourceMasks options.ProjectRoot settings.Src) composed.Sources
                    Fsc.Resources = resources
                    Fsc.RuntimeConfig = runtimeConfig
                    Fsc.Dependencies =
                        { composed.Dependencies with
                            Compiler = { Tool = "fsc"; Path = compilerPath; Sha256 = ""; Version = Csc.compilerVersion compilerPath } } }
            let rebuilt = f.Args
            if rebuilt <> args then
                failwithf "'%s': the command line rebuilt from the resolved compilation differs from the composed one:\n%s"
                    f.Name (Csc.diffList args rebuilt |> String.concat "\n")

            // HERMETIC=on: every path under the project root or the build's package folder,
            // fsc's compiler allowed under an SDK that global.json pins exactly
            do! HermeticMode.enforce f.Name (hermeticInputs f)

            return f
        }

    /// <summary>
    /// The settings `project` (a description, `ProjectPlan.make`) fills in, with the plan; as
    /// `Csc.describedSettings`: the description's framework, kind, sources (in order) and
    /// defines unless the block gives them, its references before the block's, its switches
    /// before the block's `args`, and `Doc` beside the output when it asks for documentation
    /// and the block names none. A description's `FSharp.Core` package is the default
    /// `FSharp.Core` the composition adds (`FSHARP_CORE_VERSION`).
    /// </summary>
    let describedSettings (settings: FscSettingsType) (path: string) : Recipe<ExecContext, FscSettingsType * ProjectPlan.Plan> =
        recipe {
            let! options = getCtxOptions ()
            let! ctx = getCtx ()
            let! outFile =
                match settings.Out with
                | Some out -> recipe.Return out
                | None ->
                    match Impl.fileTargets ctx.Targets |> List.filter (Impl.isRuntimeConfig >> not) with
                    | file :: _ -> recipe.Return file
                    | [] -> getTargetFile ()
            let (Filelist given) = settings.Ref |> toFileList options.ProjectRoot
            let! p = ProjectPlan.make Description.FSharp path settings.TargetFramework (Path.GetFileNameWithoutExtension outFile.Name) given
            let filesOf (paths: string list) = paths |> List.fold (fun fs f -> fs + (!! (PatternAst.escapePath f))) Fileset.Empty
            return
                { settings with
                    Project = None
                    TargetFramework = p.Framework
                    Out = Some outFile
                    Target =
                        match settings.Target, p.Kind with
                        | Auto, Description.Exe -> Exe
                        | Auto, Description.Library -> Library
                        | t, _ -> t
                    Src = if settings.Src = Fileset.Empty then filesOf p.Sources else settings.Src
                    Ref = filesOf p.References + settings.Ref
                    RefGlobal = p.GlobalRefs @ settings.RefGlobal |> List.distinctBy (fun r -> r.ToLowerInvariant ())
                    Define = (if List.isEmpty settings.Define then p.Defines else settings.Define) @ p.FrameworkDefines |> List.distinct
                    Doc =
                        if settings.Doc.IsNone && p.Doc then Some (File.make (Path.ChangeExtension (File.getSysFileName outFile, ".xml")))
                        else settings.Doc
                    CommandArgs = p.Args @ settings.CommandArgs }, p
        }

    /// <summary>
    /// Composes an `Fsc` from the settings (`composeSettings`, the argument list above), after
    /// `describedSettings` when they name a `Project`; a described compilation also gets the
    /// generated attribute source (first among the sources), the description's `.resx` pairs
    /// and the project folder as the compiler's directory.
    /// </summary>
    let ofSettings (settings: FscSettingsType) : Recipe<ExecContext, Fsc> =
        recipe {
            match settings.Project with
            | None ->
                let! f = composeSettings settings
                return f
            | Some path ->
                let! s, p = describedSettings settings path
                let! f = composeSettings s
                let generated = Option.toList p.Generated
                return { f with Fsc.Sources = (generated |> List.map fst) @ f.Sources
                                Fsc.Generated = generated @ f.Generated
                                Fsc.Resources = f.Resources @ p.Resx
                                Fsc.Directory = p.ProjectDir }
        }

    /// The runner's options for composed settings: `FailOnError` from the settings and the
    /// environment of the framework they target. What `compile` runs with.
    let runOptions (settings: FscSettingsType) : Recipe<ExecContext, FscRunOptions> =
        recipe {
            let! _, fwkInfo = Csc.frameworkFor settings.TargetFramework
            return { FscRunOptions.FailOnError = settings.FailOnError
                     FscRunOptions.FscPath = None
                     FscRunOptions.Environment = fwkInfo.EnvVars
                     FscRunOptions.Throttle = settings.Throttle }
        }

    /// <summary>
    /// Runs the compiler over a resolved compilation -- composed by `ofSettings`, or built by
    /// hand -- through the same runner as `Csc.run`: writes back missing or changed
    /// `Generated` files, creates the output directories (`--doc:` included), compiles each
    /// `.resx` whose `.resources` is missing, `needFiles` every input the command line names,
    /// and verifies the SHA-256 of every hashed reference and of the compiler before starting
    /// it; a mismatch fails the build. An empty hash (a composed compilation has none) is not
    /// checked. All arguments go into a response file; a `.dll` compiler (the SDK's
    /// `fsc.dll`) is started as `dotnet fsc.dll`.
    /// </summary>
    let run (options: FscRunOptions) (f: Fsc) : Recipe<ExecContext, unit> =
        recipe {
            let compiler = f.Dependencies.Compiler
            let args = f.Args
            let plan : CompilerRunner.RunPlan =
                { Name = f.Name
                  Tool = compiler.Tool
                  LogPrefix = "[fsc]"
                  CompilerPath = compiler.Path
                  CompilerVersion = compiler.Version
                  RequireCompiler = options.FscPath.IsNone
                  Launch =
                    match options.FscPath with
                    | Some tool -> CompilerRunner.Native tool
                    | None -> CompilerRunner.launchOf compiler.Path
                  Leading = []
                  ResponseArgs = args
                  ResponseQuoting = CompilerRunner.Verbatim
                  ClientSwitches = []
                  ClientSwitchesNote = None
                  Inputs = FscArgs.inputs args
                  Outputs = FscArgs.outputs args
                  Hashed =
                    [ for r in f.Dependencies.References do yield r.Path, r.Sha256
                      yield compiler.Path, compiler.Sha256 ]
                  Generated = f.Generated
                  Resources = f.Resources
                  RuntimeConfig = f.RuntimeConfig |> Option.map (fun path -> path, CompilerRunner.runtimeConfigContent f.Name f.Framework)
                  Environment = options.Environment
                  Directory = f.Directory
                  FailOnError = options.FailOnError
                  Diagnostics = Tool.diagnosticLevel Level.Verbose
                  Jobs = "FSC_JOBS", "XAKE_FSC_JOBS"
                  Throttle = options.Throttle }
            do! CompilerRunner.run plan
        }

    /// <summary>
    /// F# compiler task in record syntax: `ofSettings`, then `run` with the options the
    /// settings imply (`runOptions`). What `fsc { ... }` runs; replaces the 3.4 function
    /// `Fsc settings`.
    /// </summary>
    /// <param name="settings">Compiler settings</param>
    /// <returns>Recipe compiling the target</returns>
    let compile (settings: FscSettingsType) : Recipe<ExecContext, unit> =
        recipe {
            do! trace Level.Debug "Fsc: settings=%A" settings
            let! f = ofSettings settings
            let! options = runOptions (match settings.Project with Some _ -> { settings with TargetFramework = f.Framework } | None -> settings)
            do! run options f
        }
