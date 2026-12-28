namespace Xake.Hermetic.Dotnet

open System.IO

open Xake
open Xake.Dotnet

/// What the lock of a project, or its description before it has one, says (`SolutionProject.Info`).
[<Sealed>]
type SolutionProjectInfo internal (name: string, lock: string, folder: string, facts: (string * string list) option) =
    let known pick =
        match facts with
        | Some f -> pick f
        | None -> failwithf "'%s' has no lock yet ('%s'), so its assembly and frameworks are not known; update the locks" name lock
    /// The name of the assembly, without an extension. Fails for a project file without a lock.
    member _.Assembly : string = known fst
    /// The frameworks the project is built for. Fails for a project file without a lock.
    member _.Frameworks : string list = known snd
    /// The folder of the project file, absolute.
    member _.Folder = folder

/// A project of a solution in a configuration, and where it has its files. Paths are relative to the project root.
[<Sealed>]
type SolutionProject internal (name: string, configuration: string, file: string, lock: string, output: string -> string, publish: string -> string,
                               info: Recipe<ExecContext, SolutionProjectInfo>) =
    /// What `$(project)` stands for: the project file's name without its extension, or a description's `name`.
    member _.Name = name
    member _.Configuration = configuration
    /// The file `Solution.Projects` found: the project file or the description.
    member _.File = file
    /// The project's lock.
    member _.Lock = lock
    /// The folder the project is built into for a framework.
    member _.Output (framework: string) : string = output framework
    /// The folder the project runs from for a framework.
    member _.Publish (framework: string) : string = publish framework
    /// The assembly, the frameworks and the folder of the project, read from its lock: the calling target depends on it.
    member _.Info = info
    override _.ToString () = name

/// <summary>
/// Projects that reference each other, and one answer to where each of them has its files. To compile a project
/// one has to know where a neighbour's assembly is, which project makes it and where its compile is recorded; the
/// solution says that for all of them. In the paths `$(project)`, `$(configuration)` and `$(framework)` stand for the values:
/// <code>
/// let solution = {
///     Solution.Default with
///         Projects = [ "src/*/*.csproj"; "src/*/*.fsproj" ]
///         Lock     = "locks/$(project)/$(configuration).json"
///         Output   = "out/$(configuration)/$(framework)/$(project)"
///         Publish  = "publish/$(configuration)/$(framework)/$(project)" }
/// </code>
/// </summary>
type Solution = {
    /// Masks of project files (`.csproj`, `.fsproj`) and descriptions (`xake.project.json`), mixed as you like; `!` before a
    /// mask excludes from the ones before it. A mask may start with a root of `Settings`: `$(Sibling)/src/*/*.csproj`.
    Projects: string list
    /// The lock of a project in a configuration: how it is compiled. It holds every framework of the project.
    Lock: string
    /// The folder an assembly is built into. Without `$(project)` all projects share a folder, and the locks tell which
    /// project builds a file.
    Output: string
    /// The folder an application or a test project runs from: its assembly, those it references and the files of packages.
    Publish: string
    /// The configurations there are; another one is an error.
    Configurations: string list
    /// Extra roots, versions and compiler options, read inside each target, so they may come from script
    /// variables. `LockOf` is not read: `Lock` says it.
    Settings: Recipe<ExecContext, Locks.Settings>
    /// Solutions with projects this one references: one that has no lock here is looked up there, in order.
    /// `Solution.rules` takes them beside this one.
    References: Solution list
    /// How the files of a publish folder are placed.
    PublishMode: RunFolder.Mode
    /// What goes into a satellite assembly, of a project and a culture, besides the resources the lock has: translations kept outside
    /// the project. Asked in the target of the satellite, which depends on what the recipe reads.
    Satellites: SolutionProject -> string -> Recipe<ExecContext, SatelliteInputs>
} with
    /// No projects; the paths of the example above, Debug and Release.
    static member Default =
        { Projects = []
          Lock = "locks/$(project)/$(configuration).json"
          Output = "out/$(configuration)/$(framework)/$(project)"
          Publish = "publish/$(configuration)/$(framework)/$(project)"
          Configurations = [ "Debug"; "Release" ]
          Settings = recipe { return Locks.Settings.Default }
          References = []
          PublishMode = RunFolder.Clone
          Satellites = fun _ _ -> recipe { return SatelliteInputs.Default } }

/// <summary>
/// A build of a `Solution` from its locks. `lock` writes them, `build` and `publish` need the files, `rules`
/// makes those files, one rule for all the solutions of a script:
/// <code>
/// command "update-locks" { do! Solution.lock solution "Release" }
/// command "build"        { do! Solution.build solution "Release" }
/// command "publish"      { do! Solution.publish solution "Release" }
/// rules (Solution.rules [ solution ])
/// </code>
/// </summary>
[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module Solution =

    // ---- the paths ----------------------------------------------------------------------------

    /// What the names in a path stand for (`Solution.path`).
    type PathValues = { Project: string; Configuration: string; Framework: string }

    /// A built file, wherever it lies now (`Solution.projectOf`).
    type OutputFile = {
        Configuration: string
        Framework: string
        /// The name of the file: `App.dll`, `App.xml`, `App.resources.dll`; a folder before it is not looked at.
        File: string
    }

    let private same (a: string) (b: string) = System.String.Equals (a, b, System.StringComparison.OrdinalIgnoreCase)
    let private names = [ "project"; "configuration"; "framework" ]
    let private nameInPath = System.Text.RegularExpressions.Regex @"\$\(([^()]*)\)"

    /// `text` with `value` in place of each name and `literal` of the text between them. Fails at a name it does not know, a
    /// wildcard, and a group of a rule pattern, which is how 5.2.0 wrote the names; `what` is the field or the call.
    let private substitute (what: string) (literal: string -> string) (value: string -> string) (text: string) : string =
        let fail why = failwithf "%s = \"%s\": %s" what text why
        for n in names do
            if text.Contains ("(" + n + ":") then fail (sprintf "write $(%s) instead of the group (%s:..)" n n)
        if text.IndexOfAny [| '*'; '?' |] >= 0 then fail "a path, not a mask: it cannot have a wildcard"
        let text = text.Replace ('\\', '/')
        let result = System.Text.StringBuilder ()
        let mutable at = 0
        for m in nameInPath.Matches text do
            let n = m.Groups.[1].Value
            if not (List.contains n names) then
                fail (sprintf "unknown name $(%s); a path knows $(project), $(configuration) and $(framework)" n)
            result.Append(literal (text.Substring (at, m.Index - at))).Append (value n) |> ignore
            at <- m.Index + m.Length
        result.Append(literal (text.Substring at)).ToString ()

    let private fill (what: string) (text: string) project configuration framework : string =
        text |> substitute what id (function "project" -> project | "configuration" -> configuration | _ -> framework)

    let private lockOf (s: Solution) project configuration = fill "Solution.Lock" s.Lock project configuration ""
    let private outputOf (s: Solution) configuration framework project = fill "Solution.Output" s.Output project configuration framework
    let private publishOf (s: Solution) configuration framework project = fill "Solution.Publish" s.Publish project configuration framework

    /// The mask of a path: its text escaped, `any` in place of the project and the framework.
    let private maskOf (what: string) (configurations: string list) (any: string -> string) (text: string) : string =
        let choice = match configurations with [ one ] -> one | several -> "{" + String.concat "," several + "}"
        text |> substitute what
                    (fun literal -> (PatternAst.escapePath literal).Replace (",", "[,]"))
                    (function "configuration" -> any ("configuration:" + choice) | n -> any (n + ":*"))
    /// As a rule's pattern with groups, and without them.
    let private grouped (part: string) = "(" + part + ")"
    let private plain (part: string) = part.Substring (part.IndexOf ':' + 1)

    /// Fails when a path of the solution lacks a name it needs or has one it cannot have.
    let private validate (s: Solution) =
        if List.isEmpty s.Configurations then failwith "Solution.Configurations is empty; name at least one"
        for c in s.Configurations do
            if not (System.Text.RegularExpressions.Regex.IsMatch (c, @"^[\w.\-]+$")) then
                failwithf "Solution.Configurations: '%s' is not a name of a configuration" c
        let check (field: string) (text: string) (needed: string list) (allowed: string list) =
            let what = "Solution." + field
            let fail why = failwithf "%s = \"%s\": %s" what text why
            let found = ResizeArray<string> ()
            text |> substitute what id (fun n -> found.Add n; "") |> ignore
            for n in found do
                if not (List.contains n allowed) then
                    fail (sprintf "a lock holds every framework of its project, so $(%s) cannot be in its path" n)
            for n in needed do
                if not (found.Contains n) then
                    fail (sprintf "$(%s) is missing; without it two builds would write the same file" n)
        check "Lock" s.Lock [ "project"; "configuration" ] [ "project"; "configuration" ]
        check "Output" s.Output [ "configuration"; "framework" ] names
        check "Publish" s.Publish names names

    let private configured (s: Solution) (configuration: string) =
        if not (List.contains configuration s.Configurations) then
            failwithf "'%s' is not a configuration of the solution (%s); name it in Solution.Configurations"
                configuration (String.concat ", " s.Configurations)

    /// <summary>
    /// A path of a solution with the values in place of the names; reads no file, so it works outside a recipe:
    /// <code>
    /// Solution.path solution.Output { Project = "App"; Configuration = "Release"; Framework = "net8.0" }   // out/Release/net8.0/App
    /// </code>
    /// </summary>
    let path (text: string) (values: PathValues) : string =
        fill "Solution.path" text values.Project values.Configuration values.Framework

    let private full (root: string) (file: string) = Path.GetFullPath(Path.Combine (root, file)).Replace('\\', '/').TrimEnd '/'

    /// A path as the messages show it: relative to the project root when it is below it.
    let private shown (root: string) (file: string) =
        let root, file = full root "." + "/", full root file
        if file.StartsWith (root, System.StringComparison.OrdinalIgnoreCase) then file.Substring root.Length else file

    // ---- the projects -------------------------------------------------------------------------

    /// The solution a project belongs to: this one when `own` says so or it has the lock, else the first of
    /// `References` that has it.
    let rec private owner (root: string) (own: string -> bool) (s: Solution) (project: string) (configuration: string) : Solution option =
        if own project || File.Exists (full root (lockOf s project configuration)) then Some s
        else s.References |> List.tryPick (fun other -> owner root (fun _ -> false) other project configuration)

    /// `lockOf` and `outputOf` over the solution and its `References`.
    let private lockIn root own s project configuration =
        lockOf (owner root own s project configuration |> Option.defaultValue s) project configuration
    let private outputIn root own s configuration framework project =
        outputOf (owner root own s project configuration |> Option.defaultValue s) configuration framework project

    let private isDescription (file: string) = Path.GetFileName file = Description.FileName

    /// `Projects` as a fileset, the roots of `Settings` in place.
    let private filesOf (root: string) (settings: Locks.Settings) (s: Solution) : Fileset =
        let place (mask: string) =
            nameInPath.Replace (mask, fun m ->
                match settings.Roots |> List.tryFind (fst >> (=) m.Value) with
                | Some (_, dir) -> PatternAst.escapePath (full root dir)
                | None -> failwithf "Solution.Projects: \"%s\": unknown name %s; a mask of projects knows the roots of Settings.Roots" mask m.Value)
        s.Projects |> List.fold (fun (files: Fileset) (mask: string) ->
            if mask.StartsWith "!" then files -- place (mask.Substring 1) else files ++ place mask) Fileset.Empty

    /// The projects with their files, read without depending on the list or the files.
    let private filesIn (root: string) (settings: Locks.Settings) (s: Solution) : (string * string) list =
        let (Filelist found) = filesOf root settings s |> toFileList root
        [ for f in found |> List.map File.getSysFileName ->
            (if isDescription f then (Description.read f).Name else Path.GetFileNameWithoutExtension f), f ]

    /// The projects' files with their names: a project file's own name, a description's `name`.
    let private named (s: Solution) : Recipe<ExecContext, (string * string) list> =
        recipe {
            validate s
            let! options = getCtxOptions ()
            let! settings = s.Settings
            let! (Filelist found) = getFiles (filesOf options.ProjectRoot settings s)
            let named = ResizeArray<string * string> ()
            for f in found |> List.map File.getSysFileName do
                if isDescription f then
                    let! d = Description.load f
                    named.Add (d.Name, f)
                else named.Add (Path.GetFileNameWithoutExtension f, f)
            for name, same in named |> List.ofSeq |> List.groupBy (fun (n, _) -> n.ToLowerInvariant ()) do
                if same.Length > 1 then
                    failwithf "two projects of the solution are named '%s': %s" name (same |> List.map (snd >> sprintf "'%s'") |> String.concat ", ")
            return List.ofSeq named
        }

    /// What a lock says of a project's output for a framework.
    type private Built = { Name: string; LockFile: string; Framework: string; File: string; Assembly: string }

    let private outputsOf (project: string) (lock: string) (doc: Lock.Document) =
        [ for e in doc.Entries -> { Name = project; LockFile = lock; Framework = e.Framework; File = Locks.outputName e; Assembly = e.Name } ]

    /// What was read of the solutions in one build (one engine run), by the masks and the roots.
    type private Known () =
        member val Files = System.Collections.Generic.Dictionary<string list * (string * string) list, (string * string) list> (HashIdentity.Structural)
        member val Outputs = System.Collections.Generic.Dictionary<string list * (string * string) list * string * string, Built list> (HashIdentity.Structural)
    let private known = System.Runtime.CompilerServices.ConditionalWeakTable<obj, Known> ()
    let private knownOf (ctx: ExecContext) = known.GetValue (box ctx.Engine, fun _ -> Known ())

    /// From `table`, computed when it is not there or on `refresh`.
    let private remembered (gate: obj) (table: System.Collections.Generic.Dictionary<'k, 'v>) (refresh: bool) (key: 'k) (compute: unit -> 'v) : 'v =
        lock gate (fun () ->
            match table.TryGetValue key with
            | true, value when not refresh -> value
            | _ ->
                let value = compute ()
                table.[key] <- value
                value)

    /// The outputs of every project that has a lock, read once per build and again when `refresh`. Reads without
    /// depending: a target depends on its own lock, or one changed lock would rebuild every project.
    let private outputs (refresh: bool) (ctx: ExecContext) (root: string) (settings: Locks.Settings) (roots: (string * string) list) (s: Solution) (configuration: string) : Built list =
        let known = knownOf ctx
        remembered known known.Outputs refresh (s.Projects, settings.Roots, s.Lock, configuration) (fun () ->
            [ for name, _ in filesIn root settings s do
                let lockFile = lockOf s name configuration
                if File.Exists (full root lockFile) then yield! outputsOf name lockFile (Lock.read roots (full root lockFile)) ])

    let private clash (file: string) (projects: string list) =
        sprintf "%s both build '%s'; add $(project) to Solution.Output, or rename one" (projects |> List.map (sprintf "'%s'") |> String.concat " and ") file

    /// The outputs of `outputs` a file belongs to: the assembly itself, its satellite, a file named after it.
    let private belongs (framework: string) (file: string) (outputs: Built list) : Built list =
        let ofFramework = outputs |> List.filter (fun o -> same o.Framework framework)
        let satellite = ".resources.dll"
        match ofFramework |> List.filter (fun o -> same o.File file) with
        | [] when file.EndsWith (satellite, System.StringComparison.OrdinalIgnoreCase) ->
            ofFramework |> List.filter (fun o -> same o.Assembly (file.Substring (0, file.Length - satellite.Length)))
        | [] -> ofFramework |> List.filter (fun o -> same o.Assembly (Path.GetFileNameWithoutExtension file))
        | exact -> exact

    /// The projects of the solution that build `file`.
    let private builders (s: Solution) (configuration: string) (framework: string) (file: string) : Recipe<ExecContext, Built list> =
        recipe {
            let! ctx = getCtx ()
            let! options = getCtxOptions ()
            let! settings = s.Settings
            let! roots = Roots.currentWith settings.Roots
            let find refresh = outputs refresh ctx options.ProjectRoot settings roots s configuration |> belongs framework file
            // the locks may have changed since they were read (an import earlier in this run)
            let current (o: Built) =
                let lockFile = full options.ProjectRoot o.LockFile
                File.Exists lockFile && outputsOf o.Name o.LockFile (Lock.read roots lockFile) |> List.contains o
            match find false with
            | [ one ] when current one -> return [ one ]
            | _ -> return find true
        }

    /// What the lock of a project says, or its description before it has one. The calling target depends on what is read.
    let private infoOf (s: Solution) (configuration: string) (name: string) (file: string) : Recipe<ExecContext, SolutionProjectInfo> =
        recipe {
            let! options = getCtxOptions ()
            let root = options.ProjectRoot
            let! settings = s.Settings
            let lockFile = lockOf s name configuration
            let! entries =
                if File.Exists (full root lockFile) then recipe {
                    let! doc = Lock.loadWith settings.Roots lockFile
                    return doc.Entries }
                else recipe { return [] }
            // a recorded lock names the project file, under a root that may have moved; a generated one does not
            let recorded = entries |> List.tryPick (fun e -> match e.Evaluation.Project with "" -> None | p -> Some p)
            let! description =
                if isDescription file && (recorded.IsNone || List.isEmpty entries) then recipe {
                    let! d = Description.load file
                    return Some d }
                else recipe { return None }
            let projectFile =
                match recorded, description with
                | Some p, _ -> p
                | None, Some d -> Path.Combine (Path.GetDirectoryName file, d.Project)
                | None, None -> file
            let facts =
                match entries, description with
                | e :: _, _ -> Some (e.Name, entries |> List.map (fun e -> e.Framework) |> List.distinct)
                | [], Some d -> Some (defaultArg d.AssemblyName d.Name, d.Frameworks)
                | [], None -> None
            return SolutionProjectInfo (name, lockFile, full root (Path.GetDirectoryName (full root projectFile)), facts)
        }

    let private projectAt (s: Solution) (configuration: string) (name: string, file: string) : SolutionProject =
        SolutionProject (name, configuration, file.Replace ('\\', '/'), lockOf s name configuration,
                         (fun framework -> outputOf s configuration framework name), (fun framework -> publishOf s configuration framework name),
                         infoOf s configuration name file)

    /// The solution's own file of the project `name`.
    let private fileOf (s: Solution) (name: string) : Recipe<ExecContext, (string * string) option> =
        recipe {
            let! ctx = getCtx ()
            let! options = getCtxOptions ()
            let! settings = s.Settings
            let known = knownOf ctx
            let find refresh =
                remembered known known.Files refresh (s.Projects, settings.Roots) (fun () -> filesIn options.ProjectRoot settings s)
                |> List.tryFind (fun (n, _) -> same n name)
            return match find false with Some found -> Some found | None -> find true
        }

    /// Asks `find` of the solutions in order, then of their `References`: the first answer and the solution that gave it.
    let rec private firstOf (find: Solution -> Recipe<ExecContext, 'a option>) (solutions: Solution list) : Recipe<ExecContext, (Solution * 'a) option> =
        recipe {
            match solutions with
            | [] -> return None
            | s :: others ->
                let! found = find s
                let! found =
                    match found with
                    | Some x -> recipe { return Some (s, x) }
                    | None -> firstOf find (s.References @ others)
                return found
        }

    /// <summary>
    /// The project of that name, in the solution or its `References`. Its paths read no file; `Info` reads the lock.
    /// <code>
    /// let! p = Solution.project solution "Release" "App"
    /// let! info = p.Info
    /// do! need [ p.Output "net8.0" + "/" + info.Assembly + ".dll" ]
    /// </code>
    /// </summary>
    let project (s: Solution) (configuration: string) (name: string) : Recipe<ExecContext, SolutionProject> =
        recipe {
            validate s
            configured s configuration
            let! found = firstOf (fun s -> fileOf s name) [ s ]
            match found with
            | None -> return failwithf "no project '%s' in the solution or its References" name
            | Some (s, found) -> return projectAt s configuration found
        }

    /// All projects of the solution, without those of its `References`. The calling target depends on the list of files, not on what is in them.
    let projects (s: Solution) (configuration: string) : Recipe<ExecContext, SolutionProject list> =
        recipe {
            validate s
            configured s configuration
            let! ctx = getCtx ()
            let! options = getCtxOptions ()
            let! settings = s.Settings
            let! (Filelist found) = getFiles (filesOf options.ProjectRoot settings s)
            let known = knownOf ctx
            let read refresh =
                remembered known known.Files refresh (s.Projects, settings.Roots) (fun () -> filesIn options.ProjectRoot settings s)
            // a file more or less than remembered: an import earlier in this run
            let files = read false
            let now = found |> List.map File.getSysFileName
            let files = if List.map snd files = now then files else read true
            return files |> List.map (projectAt s configuration)
        }

    /// <summary>
    /// The project that builds a file, by the file's name: for a step after the compile (obfuscation, signing,
    /// packaging), where the file lies in a folder of the script's. Looked for in the solution, then in its
    /// `References`. The calling target depends on the lock of the project found.
    /// <code>
    /// let! p = Solution.projectOf solution { Configuration = "Release"; Framework = "net472"; File = "Acme.Chart.dll" }
    /// </code>
    /// </summary>
    let projectOf (s: Solution) (file: OutputFile) : Recipe<ExecContext, SolutionProject> =
        let name = Path.GetFileName file.File
        recipe {
            validate s
            configured s file.Configuration
            let! options = getCtxOptions ()
            let! found =
                [ s ] |> firstOf (fun s -> recipe {
                    let! found = builders s file.Configuration file.Framework name
                    return if List.isEmpty found then None else Some found })
            match found with
            | Some (s, [ o ]) ->
                do! needFiles (Filelist [ File.make (full options.ProjectRoot o.LockFile) ])
                let! p = project { s with References = [] } file.Configuration o.Name
                return p
            | Some (_, several) ->
                return failwithf "%s all build '%s' for %s in %s: its name does not tell the project"
                    (several |> List.map (fun o -> sprintf "'%s'" o.Name) |> String.concat ", ") name file.Framework file.Configuration
            | None -> return failwithf "no project of the solution builds '%s' for %s in %s" name file.Framework file.Configuration
        }

    // ---- the locks ----------------------------------------------------------------------------

    /// `lockOf` and `outputOf` for writing the locks of the solution's own projects.
    let private placesOf (s: Solution) : Recipe<ExecContext, (string -> string -> string) * (string -> string -> string -> string)> =
        recipe {
            let! options = getCtxOptions ()
            let! settings = s.Settings
            let names = filesIn options.ProjectRoot settings s |> List.map fst
            let isOwn (name: string) = names |> List.exists (same name)
            return lockIn options.ProjectRoot isOwn s, outputIn options.ProjectRoot isOwn s
        }

    /// <summary>
    /// The options of an import the script makes itself, with the solution's places, roots and configurations. For what
    /// `lock` does not ask for: msbuild properties, the version token, WPF projects after the others are built. It records
    /// all of `Configurations`, unless the script names fewer. Descriptions go where the mask of `Projects` finds them, when it is one with
    /// one `*` (`src/*/xake.project.json`), else beside the project files.
    /// <code>
    /// let! options = Solution.importOptions solution
    /// let! _ = Import.record { options with Properties = [ "Brand", "Acme" ]; VersionToken = true } files
    /// </code>
    /// </summary>
    let importOptions (s: Solution) : Recipe<ExecContext, Import.RecordOptions> =
        recipe {
            validate s
            let! options = getCtxOptions ()
            let! settings = s.Settings
            let! lockOf, outOf = placesOf s
            // the one mask of descriptions with one `*` says where a project has its own
            let descriptions = s.Projects |> List.filter (fun m -> not (m.StartsWith "!") && m.EndsWith ("/" + Description.FileName))
            let descriptionOf =
                match descriptions with
                | [ mask ] when mask.Split('*').Length = 2 && mask.IndexOfAny [| '?'; '['; '{' |] < 0 ->
                    let mask = settings.Roots |> List.fold (fun (m: string) (token, dir) -> m.Replace (token, full options.ProjectRoot dir)) mask
                    fun (file: string) -> mask.Replace ("*", Path.GetFileNameWithoutExtension file)
                | _ -> Import.RecordOptions.Default.DescriptionOf
            return
                { Import.RecordOptions.Default with
                    Configurations = s.Configurations; Roots = settings.Roots; LockOf = lockOf; OutOf = outOf; DescriptionOf = descriptionOf }
        }

    /// The settings of a compile: a project's lock is found in the solution and its `References`.
    let private settingsOf (s: Solution) : Recipe<ExecContext, Locks.Settings> =
        recipe {
            let! options = getCtxOptions ()
            let! settings = s.Settings
            return { settings with LockOf = lockIn options.ProjectRoot (fun _ -> false) s }
        }

    /// The recorded paths of referenced projects that are not where `Output` puts them: the locks were written for
    /// another layout, and a build would find no rule for the path, or an old file there.
    let private misplaced (root: string) (roots: (string * string) list) (s: Solution) (configuration: string) (lockFile: string) (e: Lock.Entry) =
        let at (project: string) (configuration: string) (framework: string) =
            owner root (fun _ -> false) s project configuration |> Option.map (fun o -> full root (outputOf o configuration framework project))
        let message (path: string) (folder: string) =
            sprintf "the lock '%s' names '%s', but Solution.Output puts it in '%s'; update the locks" lockFile (shown root path) (shown root folder)
        match e.Recorded with
        | Some r ->
            [ for p in r.Projects do
                match at p.Name p.Configuration p.Framework with
                | Some folder when not (same folder (full root (Path.GetDirectoryName p.Path))) -> yield message p.Path folder
                | _ -> () ]
        | None ->
            // a generated lock names the projects and, unhashed, their outputs, not which framework it took
            let outputs = e.Dependencies.References |> List.filter (fun r -> r.Sha256 = "") |> List.map (fun r -> full root r.Path)
            [ for name in e.Evaluation.ProjectRefs do
                match Locks.refConfig configuration (fun c -> (owner root (fun _ -> false) s name c).IsSome) with
                | None -> ()
                | Some c ->
                    let expected =
                        [ for r in (Lock.read roots (full root (lockIn root (fun _ -> false) s name c))).Entries do
                            yield (at name c r.Framework).Value + "/" + r.Name + ".dll" ]
                    let isExpected path = expected |> List.exists (same path)
                    if not (List.isEmpty expected) && not (outputs |> List.exists isExpected) then
                        match outputs |> List.tryFind (fun o -> expected |> List.exists (fun x -> same (Path.GetFileName x) (Path.GetFileName o))) with
                        | Some path -> yield message path (Path.GetDirectoryName(List.head expected).Replace ('\\', '/'))
                        | None -> () ]

    /// The projects' locks, read. Fails, naming all of them, when one is missing, when two projects build one file
    /// and when a lock was written for another `Output`.
    let private locks (s: Solution) (configuration: string) : Recipe<ExecContext, (string * Lock.Document) list> =
        recipe {
            configured s configuration
            let! named = named s
            let! options = getCtxOptions ()
            let root = options.ProjectRoot
            let missing = named |> List.filter (fun (n, _) -> not (File.Exists (full root (lockOf s n configuration))))
            if not (List.isEmpty missing) then
                failwithf "no %s lock for %s; update the locks (Solution.lock) and commit them" configuration
                    (missing |> List.map (fun (n, _) -> sprintf "'%s' ('%s')" n (lockOf s n configuration)) |> String.concat ", ")
            let! settings = s.Settings
            let! roots = Roots.currentWith settings.Roots
            let docs = ResizeArray<string * Lock.Document> ()
            for name, _ in named do
                let! doc = Lock.loadWith settings.Roots (lockOf s name configuration)
                docs.Add (name, doc)
            let clashes =
                [ for name, doc in docs do
                    for e in doc.Entries -> outputOf s configuration e.Framework name + "/" + Locks.outputName e, name ]
                |> List.groupBy (fun (file, _) -> file.ToLowerInvariant ())
                |> List.filter (fun (_, builds) -> builds.Length > 1)
                |> List.map (fun (_, builds) -> clash (fst builds.Head) (builds |> List.map snd))
            let moved =
                [ for name, doc in docs do
                    for e in doc.Entries do yield! misplaced root roots s configuration (lockOf s name configuration) e ]
            match clashes @ moved with
            | [] -> return List.ofSeq docs
            | problems -> return failwith (problems |> List.distinct |> List.truncate 10 |> String.concat "\n")
        }

    /// Descriptions in the order their locks are written: the referenced ones first.
    let private inOrder (described: (Description.Project * string) list) =
        let names = described |> List.map (fun (d, _) -> d.Name)
        let rec next (written: string list) (rest: (Description.Project * string) list) =
            // a reference to a project file of the solution has its lock by now
            let ready, later =
                rest |> List.partition (fun (d, _) -> d.ProjectRefs |> List.forall (fun r -> List.contains r written || not (List.contains r names)))
            match ready, later with
            | [], [] -> []
            | [], _ -> failwithf "projects of the solution reference each other in a circle: %s" (later |> List.map (fun (d, _) -> "'" + d.Name + "'") |> String.concat ", ")
            | _ -> ready @ next (written @ (ready |> List.map (fun (d, _) -> d.Name))) later
        next [] described

    /// <summary>
    /// Writes the locks of every project in `configuration`. A project file is asked of msbuild
    /// (`Import.record`), a description is resolved here (`Locks.generate`). A lock whose text does not
    /// change is not written. A script's target for a developer, not for CI.
    /// </summary>
    let lock (s: Solution) (configuration: string) : Recipe<ExecContext, unit> =
        recipe {
            configured s configuration
            let! named = named s
            let! settings = s.Settings
            let! lockOfAny, outputOfAny = placesOf s
            match named |> List.filter (snd >> isDescription >> not) |> List.map snd with
            | [] -> ()
            | files ->
                let! options = importOptions s
                let options =
                    { options with
                        Configurations = [ configuration ]
                        // nothing is written there: the lock has all a build reads. The path names the folder
                        // of the generated sources, and a lock's own path is unique, so two solutions
                        // over one project (brands) do not share it
                        DescriptionOf = fun file ->
                            Path.ChangeExtension (lockOf s (Path.GetFileNameWithoutExtension file) configuration, null) + "/" + Description.FileName }
                let! _ = Import.recordWith false options files
                ()
            let described = ResizeArray<Description.Project * string> ()
            for _, f in named |> List.filter (snd >> isDescription) do
                let! d = Description.load f
                described.Add (d, f)
            for _, f in inOrder (List.ofSeq described) do
                do! Locks.generateWith settings.Roots lockOfAny outputOfAny configuration f
        }

    /// Fails when a project has no lock or a stale one, naming what changed, when two projects build one file, and
    /// when a lock was written for another `Output`. Warns of a lock whose project is not in `Projects`. Builds nothing.
    let check (s: Solution) (configuration: string) : Recipe<ExecContext, unit> =
        recipe {
            let! docs = locks s configuration
            let! settings = s.Settings
            let! options = getCtxOptions ()
            let own = docs |> List.map (fun (name, _) -> full options.ProjectRoot (lockOf s name configuration))
            let (Filelist found) = !! (maskOf "Solution.Lock" [ configuration ] plain s.Lock) |> toFileList options.ProjectRoot
            for lockFile in found |> List.map (File.getSysFileName >> full options.ProjectRoot) do
                if not (own |> List.exists (same lockFile)) then
                    do! Lock.warnUser (sprintf "the lock '%s' is of no project in Solution.Projects; delete it if the project is gone" (shown options.ProjectRoot lockFile))
            do! Locks.checkWith settings.Roots [ for name, _ in docs -> lockOf s name configuration ]
        }

    /// Builds every project of the solution from its lock, with the satellite assemblies the lock knows (not those a
    /// script makes of other resources): needs the outputs `rules` make. Nothing but the locks and the list of
    /// projects is read.
    let build (s: Solution) (configuration: string) : Recipe<ExecContext, unit> =
        recipe {
            let! docs = locks s configuration
            let! settings = s.Settings
            do! Locks.fetchAhead configuration (List.map snd docs)
            let targets = ResizeArray<string> ()
            for name, doc in docs do
                for e in doc.Entries do
                    let folder = outputOf s configuration e.Framework name
                    targets.Add (folder + "/" + Locks.outputName e)
                    let! satellites = Locks.satellitesOf settings (lockOf s name configuration) e.Framework folder
                    targets.AddRange satellites
            do! need (List.ofSeq targets)
        }

    /// Makes a publish folder, one to run from, for every application and test project (`Locks.runs`).
    let publish (s: Solution) (configuration: string) : Recipe<ExecContext, unit> =
        recipe {
            let! docs = locks s configuration
            do! need
                    [ for name, doc in docs do
                        for e in doc.Entries do
                            if Locks.runs e then yield publishOf s configuration e.Framework name + "/" + RunFolder.Manifest ]
        }

    // ---- the rule -----------------------------------------------------------------------------

    /// What a file of a solution is.
    type private Kind =
        | Assembly
        | Docs
        | Satellite of culture: string
        | Folder

    /// The masks of the solution's files.
    let private kinds (part: string -> string) (s: Solution) =
        let output = maskOf "Solution.Output" s.Configurations part s.Output
        [ Assembly, output + "/" + part "file:*" + ".{dll,exe}"
          Docs, output + "/" + part "file:*" + ".xml"
          Satellite "", output + "/" + part "culture:*" + "/" + part "file:*" + ".resources.dll"
          Folder, maskOf "Solution.Publish" s.Configurations part s.Publish + "/" + RunFolder.Manifest ]

    /// `kinds grouped`, asked for every target of every solution: remembered by what it is made of.
    let private groupedKinds =
        let known = System.Collections.Concurrent.ConcurrentDictionary<string * string * string list, (Kind * string) list> (HashIdentity.Structural)
        fun (s: Solution) -> known.GetOrAdd ((s.Output, s.Publish, s.Configurations), fun _ -> kinds grouped s)

    /// A file as one solution sees it: the project only when the path names it.
    type private Fit = { Solution: Solution; Kind: Kind; Project: string option; Configuration: string; Framework: string }

    let private fit (root: string) (file: string) (s: Solution) : Fit option =
        groupedKinds s |> List.tryPick (fun (kind, mask) ->
            Path.matchGroups mask root file |> Option.map (fun groups ->
                let groups = Map.ofList groups
                { Solution = s; Project = Map.tryFind "project" groups; Configuration = groups.["configuration"]; Framework = groups.["framework"]
                  Kind = match kind with Satellite _ -> Satellite groups.["culture"] | k -> k }))

    /// The project of a fit and its lock, or why there is none.
    let private resolve (shown: string) (f: Fit) : Recipe<ExecContext, Result<string * string, string>> =
        recipe {
            match f.Project with
            | Some name -> return Ok (name, lockOf f.Solution name f.Configuration)
            | None ->
                let! found = builders f.Solution f.Configuration f.Framework (Path.GetFileName shown)
                match found with
                | [ o ] -> return Ok (o.Name, o.LockFile)
                | [] -> return Result.Error (sprintf "no project of the solution builds '%s'" shown)
                | several -> return Result.Error (clash shown (several |> List.map (fun o -> o.Name)))
        }

    /// <summary>
    /// Makes the target of the calling rule, a file of one of the solutions, as the rule of `rules` does: an assembly from its lock, its XML
    /// docs, a satellite assembly or a publish folder. For a rule of the script's own over some of these files:
    /// <code>
    /// "out/Release/(framework:*)/App.exe" ..> recipe {
    ///     do! Solution.make [ solution ]
    ///     do! trace Level.Message "App is built" }
    /// </code>
    /// </summary>
    let make (solutions: Solution list) : Recipe<ExecContext, unit> =
        recipe {
            let! options = getCtxOptions ()
            let root = options.ProjectRoot
            let! target = getTargetFile ()
            let file = shown root (File.getSysFileName target)
            let fits = solutions |> List.choose (fit root target.Name)
            let answers = ResizeArray<Fit * string * string> ()
            let problems = ResizeArray<string> ()
            for f in fits do
                let! found = resolve file f
                match found with
                // the path names a project: this solution's only if it has the lock, where another one fits too
                | Ok (_, lock) when f.Project.IsSome && fits.Length > 1 && not (File.Exists (full root lock)) ->
                    problems.Add (sprintf "there is no lock '%s'" lock)
                | Ok (name, lock) -> answers.Add (f, name, lock)
                | Result.Error why -> problems.Add why
            match List.ofSeq answers with
            | [] when fits.IsEmpty -> failwithf "'%s' is not a file of the solutions" file
            | [] -> failwith (problems |> Seq.distinct |> String.concat "\n")
            | _ :: _ :: _ as several ->
                failwithf "'%s' is a file of several solutions: %s" file
                    (several |> List.map (fun (_, name, lock) -> sprintf "'%s' ('%s')" name lock) |> String.concat ", ")
            | [ f, name, lockFile ] ->
                let s = f.Solution
                let! settings = s.Settings
                let compile = { settings with LockOf = lockIn root (fun _ -> false) s }
                match f.Kind with
                | Assembly -> do! Locks.compile compile lockFile f.Framework
                | Docs -> do! Locks.doc compile lockFile f.Framework
                | Satellite culture ->
                    let! p = project { s with References = [] } f.Configuration name
                    let! inputs = s.Satellites p culture
                    do! Locks.satellite compile lockFile f.Framework inputs
                | Folder ->
                    let own = same name
                    do! Locks.runFolderWith settings.Roots s.PublishMode (lockIn root own s) (outputIn root own s) f.Configuration f.Framework name
        }

    /// Where a mask starts outside the project root: `../`, a drive, `/`.
    let private outside = System.Text.RegularExpressions.Regex @"^((\.\./)+|[A-Za-z]:/|/)"

    /// <summary>
    /// The rule for every file of the solutions: assemblies, their XML docs, satellite assemblies, publish folders. One rule, however many
    /// solutions: the path of a file tells the solution, the project, the configuration and the framework. (One more for each place outside
    /// the project root.) List all solutions of the script, those of `References` too:
    /// <code>
    /// rules (Solution.rules [ main; tools ])
    /// </code>
    /// A rule of the script for one of these files wins when its pattern has more literal text. A path with a wrong or missing name fails here,
    /// when the script starts.
    /// </summary>
    let rules (solutions: Solution list) : Rule<ExecContext> list =
        if List.isEmpty solutions then failwith "Solution.rules: name at least one solution"
        List.iter validate solutions
        solutions |> List.collect (kinds plain >> List.map snd) |> List.distinct
        |> List.groupBy (fun mask -> (outside.Match mask).Value)
        |> List.map (fun (place, masks) ->
            let pattern =
                match masks |> List.map (fun m -> m.Substring place.Length) with
                | [ one ] -> place + one
                | several -> place + "{" + String.concat "," several + "}"
            pattern ..> make solutions)
