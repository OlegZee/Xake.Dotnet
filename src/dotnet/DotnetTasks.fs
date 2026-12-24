namespace Xake.Dotnet

open System.IO
open System.Resources

open Xake
open Xake.Tasks

[<AutoOpen>]
module DotNetTaskTypes =

    // CSC task and related types
    type TargetType = |Auto |AppContainerExe |Exe |Library |Module |WinExe |WinmdObj
    type TargetPlatform = |AnyCpu |AnyCpu32Preferred |ARM | X64 | X86 |Itanium
    // see http://msdn.microsoft.com/en-us/library/78f4aasd.aspx
    // defines, optimize, warn, debug, platform

    type MsbVerbosity = | Quiet | Minimal | Normal | Detailed | Diag


module internal Impl =
    /// Escapes argument according to CSC.exe rules (see http://msdn.microsoft.com/en-us/library/78f4aasd.aspx)
    let escapeArgument (str:string) = Tool.quoteArgument str

    let isEmpty str = System.String.IsNullOrWhiteSpace(str)

    /// Gets the path relative to specified root path
    let getRelative (root:string) (path:string) =

        // TODO reimplement and test
        match true with
        | _ when isEmpty root ->
            path
        | _ when path.ToLowerInvariant().StartsWith (root.ToLowerInvariant()) ->
            path.Substring(root.Length).TrimStart('/', '\\')
        | _ -> path

    let endsWith e (str:string) = str.EndsWith (e, System.StringComparison.OrdinalIgnoreCase)
    let (|EndsWith|_|) e str = if endsWith e str then Some () else None

    let resolveTarget  =
        function
        | EndsWith ".dll" -> Library
        | EndsWith ".exe" -> Exe
        | _ -> Library

    let rec targetStr fileName = function
        |AppContainerExe -> "appcontainerexe" |Exe -> "exe" |Library -> "library" |Module -> "module" |WinExe -> "winexe" |WinmdObj -> "winmdobj"
        |Auto -> fileName |> resolveTarget |> targetStr fileName

    /// The content of the `<output>.runtimeconfig.json` that `dotnet <output>` needs, for a
    /// `netN.0` framework (N >= 5); `None` for anything else (netstandard, .NET Framework, "").
    /// It is what `dotnet build` writes by default (no roll-forward settings): same keys, same
    /// order, no trailing newline.
    let runtimeConfigContent (framework: string) : string option =
        Option.ofObj framework
        |> Option.bind DotNetFwk.sdkImpl.netcoreMoniker
        |> Option.map (fun moniker ->
            let major = moniker.Substring(3).Split('.').[0]
            String.concat "\n"
                [ "{"
                  "  \"runtimeOptions\": {"
                  sprintf "    \"tfm\": \"%s\"," moniker
                  "    \"framework\": {"
                  "      \"name\": \"Microsoft.NETCore.App\","
                  sprintf "      \"version\": \"%s.0.0\"" major
                  "    },"
                  "    \"configProperties\": {"
                  "      \"System.Runtime.Serialization.EnableUnsafeBinaryFormatterSerialization\": false"
                  "    }"
                  "  }"
                  "}" ])

    let isRuntimeConfig (file: File) = file |> File.getFileName |> endsWith ".runtimeconfig.json"

    /// The rule's file targets (none for a phony action or outside a rule).
    let fileTargets (targets: Target list) =
        targets |> List.choose (function FileTarget f -> Some f | _ -> None)

    /// The `.runtimeconfig.json` the rule declares among its targets, checked against the
    /// output and the framework, with the compilation's target type: `None` and the target as
    /// given when the rule declares none (a single-file rule, record syntax with `Out` outside
    /// a rule). A declared one makes an `Auto` target an executable (the runtimeconfig is what
    /// `dotnet <output>` starts it with); it fails for a library target, a framework that is not
    /// `netN.0`, a name that is not the output's (`app.dll` -> `app.runtimeconfig.json`), and
    /// more than one declared.
    let declaredRuntimeConfig (targets: File list) (outFile: File) (framework: string) (target: TargetType) : string option * TargetType =
        match targets |> List.filter isRuntimeConfig with
        | [] -> None, target
        | [ rc ] ->
            let rcName = File.getFileName rc
            let outPath = File.getSysFileName outFile
            let expected = System.IO.Path.ChangeExtension (outPath, ".runtimeconfig.json")
            if File.make expected <> rc then
                failwithf "'%s' is declared as a target, but the output is '%s', whose runtimeconfig is '%s'"
                    rcName (File.getFileName outFile) (System.IO.Path.GetFileName expected)
            let effective =
                match target with
                | Auto -> Exe
                | Exe | WinExe | AppContainerExe -> target
                | other -> failwithf "'%s' is declared as a target, but '%s' is compiled as a %A, not an application" rcName (File.getFileName outFile) other
            match runtimeConfigContent framework with
            | None ->
                failwithf "'%s' is declared as a target, but %s applications do not use one"
                    rcName (match framework with null | "" -> "this framework's" | f -> f)
            | Some _ -> Some (File.getSysFileName rc), effective
        | many ->
            failwithf "more than one runtimeconfig is declared as a target: %s" (many |> List.map File.getFileName |> String.concat ", ")

    let platformStr = function
        |AnyCpu -> "anycpu" |AnyCpu32Preferred -> "anycpu32preferred" |ARM -> "arm" | X64 -> "x64" | X86 -> "x86" |Itanium -> "itanium"

    /// Forwarder to `Tool.diagnosticLevel`.
    let levelFromString defaultLevel (text:string) :Level = Tool.diagnosticLevel defaultLevel text
    let inline coalesce ls = //: 'a option list -> 'a option =
        ls |> List.fold (fun r a -> if Option.isSome r then r else a) None

    /// Makes resource name given the file name
    let makeResourceName (options:ResourceSetOptions) baseDir resxfile =

        let baseName = Path.GetFileName(resxfile)

        let baseName =
            match options.DynamicPrefix,baseDir with
            | true, Some dir ->
                let path = Path.GetDirectoryName(resxfile) |> getRelative (Path.GetFullPath(dir))
                if not <| isEmpty path then
                    path.Replace(Path.DirectorySeparatorChar, '.').Replace(':', '.') + "." + baseName
                else
                    baseName
            | _ ->
                baseName

        match options.Prefix with
            | Some prefix -> prefix + "." + baseName
            | _ -> baseName

    let collectResInfo pathRoot = function
        |ResourceFileset (o,Fileset (fo,fs)) ->
            let mapFile file =
                let resname = makeResourceName o fo.BaseDir (File.getSysFileName file) in
                (resname,file)

            let (Filelist l) = Fileset (fo,fs) |> (toFileList pathRoot) in
            l |> List.map mapFile

    /// Whether mask text holds a wildcard: `*`, `?`, or a class or braces not escaped with `\`.
    let isWild (mask: string) =
        let rec scan i =
            if i >= mask.Length then false
            else
                match mask.[i] with
                | '\\' -> scan (i + 2)
                | '*' | '?' | '[' | '{' -> true
                | _ -> scan (i + 1)
        scan 0

    let private includesWild (Fileset (_, elements)) =
        elements |> List.exists (function Includes m -> isWild (Path.maskText m) | Excludes _ -> false)

    /// The files of a fileset. One with a wildcard goes through `getFiles`, a dependency on the
    /// fileset: a file added under the mask reruns the target. A list of names needs none.
    let trackedFiles (fileset: Fileset) : Recipe<ExecContext, Filelist> =
        recipe {
            let! options = getCtxOptions ()
            let! files =
                if includesWild fileset then getFiles fileset
                else recipe { return toFileList options.ProjectRoot fileset }
            return files
        }

    /// Records the dependency of `trackedFiles` for resource filesets.
    let trackResources (resources: ResourceFileset list) : Recipe<ExecContext, unit> =
        recipe {
            for (ResourceFileset (_, fileset)) in resources do
                let! _ = trackedFiles fileset
                ()
        }

    /// The masks of a source fileset as a lock keeps them (`Csc.SourceMasks`): absolute, in
    /// order, an exclude with `!`. The folders a mask shares with the project root are written as
    /// they are on disk (a lock puts `$(ProjectRoot)` there), the rest is mask text; a
    /// description's masks have the same form. `[]` for a fileset without a wildcard, and for a
    /// case-sensitive one, which a mask alone does not describe.
    let sourceMasks (root: string) (Fileset (options, elements) as fileset) : string list =
        if options.CaseSensitive || not (includesWild fileset) then [] else
        let full (dir: string) = (Path.GetFullPath (if isEmpty dir then "." else dir)).Replace('\\', '/').TrimEnd '/'
        let baseDir = PatternAst.escapePath (full (options.BaseDir |> Option.defaultValue root))
        let isRooted (mask: string) = mask.StartsWith "/" || (mask.Length > 1 && mask.[1] = ':')
        // `.` and `..` can only lead a mask (one after a wildcard is an error, XP012)
        let rec under (dir: string) (mask: string) =
            if mask.StartsWith "./" then under dir (mask.Substring 2)
            elif mask.StartsWith "../" then
                under (match dir.LastIndexOf '/' with i when i >= 0 -> dir.Substring (0, i) | _ -> dir) (mask.Substring 3)
            else dir + "/" + mask
        let rec real folders segments =
            match folders, segments with
            | (folder: string) :: fs, segment :: rest when PatternAst.escapePath folder = segment && not (List.isEmpty rest) -> folder :: real fs rest
            | _ -> segments
        let folders = (full root).Split '/' |> List.ofArray
        let absolute mask =
            (if isRooted mask then mask else under baseDir mask).Split '/' |> List.ofArray |> real folders |> String.concat "/"
        elements |> List.map (function
            | Includes m -> absolute (Path.maskText m)
            | Excludes m -> "!" + absolute (Path.maskText m))

    /// Compiles a `.resx` to a `.resources` file: one body for both targets, `Resx.compile`
    /// (`ResxFormat`), which follows the .NET SDK's `GenerateResource` byte for byte -- strings,
    /// typed values, `ResXNullRef`, `ResXFileRef` (text in the named encoding, code pages
    /// included; `byte[]`; images and other types as activator streams), `bytearray.base64`
    /// and `binary.base64` payloads. `ResxTests` compare it against msbuild.
    /// A resx of strings (and primitives) compiles to the classic format any runtime reads; any
    /// other entry makes the output preserialized (`System.Resources.Extensions`), which the
    /// assembly carrying it needs at run time: in .NET 5+'s shared framework, a package
    /// reference on .NET Framework (`ResxFormat.needsExtensions` tells which format a file is).
    /// Before, net462 used `ResXResourceReader` and wrote the classic BinaryFormatter format;
    /// both targets now write the same bytes.
    let compileResx (resxfile:File) (rcfile:File) =
        Xake.Dotnet.Resx.compile (File.getSysFileName resxfile) (File.getSysFileName rcfile)

    let compileResxFiles = function
        | (res,(file:File)) when file |> File.getFileName |> endsWith ".resx" ->
            let tempfile = Path.GetTempFileName() |> File.make
            do compileResx file tempfile
            (Path.ChangeExtension(res,".resources"),tempfile,true)
        | (res,file) ->
            (res,file,false)

    /// Forwarder to `Tool.failOnExitCode`.
    let failOnExitCode failOnError (name: string) exitCode = Tool.failOnExitCode failOnError name exitCode
