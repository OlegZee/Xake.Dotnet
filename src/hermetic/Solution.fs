namespace Xake.Hermetic.Dotnet

open System.IO

open Xake
open Xake.Dotnet

/// <summary>
/// The projects a script builds from locks, and where the files of that build go. The three paths are
/// patterns with the groups `project`, `configuration` and `framework`: the same text is a rule's
/// pattern and makes the path, so the two cannot differ.
/// <code>
/// let solution = {
///     Solution.Default with
///         Projects = !! "src/*/*.csproj" + !! "src/*/*.fsproj"
///         Locks    = "locks/(project:*)/(configuration:*).json"
///         Outputs  = "out/(configuration:*)/(framework:*)/(project:*)"
///         Runs     = "run/(configuration:*)/(framework:*)/(project:*)" }
/// </code>
/// </summary>
type Solution = {
    /// Project files (`.csproj`, `.fsproj`) and descriptions (`xake.project.json`), mixed as you like.
    Projects: Fileset
    /// The lock of a project in a configuration; it holds every framework of the project.
    Locks: string
    /// The folder an assembly is built into. Without `(project:*)` all projects share a folder, and the locks
    /// tell which project builds a file.
    Outputs: string
    /// The folder an application or a test project runs from.
    Runs: string
    /// Extra roots, versions and compiler options, read inside each target, so they may come from script
    /// variables. `LockOf` is not read: `Locks` says it.
    Settings: Recipe<ExecContext, Locks.Settings>
    /// Solutions with projects this one references: one that has no lock here is looked up there, in order.
    /// Their rules are not part of `Solution.rules` of this one.
    References: Solution list
    /// How the files of a run folder are placed.
    RunMode: RunFolder.Mode
} with
    /// No projects; the paths of the example above.
    static member Default =
        { Projects = Fileset.Empty
          Locks = "locks/(project:*)/(configuration:*).json"
          Outputs = "out/(configuration:*)/(framework:*)/(project:*)"
          Runs = "run/(configuration:*)/(framework:*)/(project:*)"
          Settings = recipe { return Locks.Settings.Default }
          References = []
          RunMode = RunFolder.Clone }

/// <summary>
/// A build of a `Solution` from its locks. `lock` writes them, `build` and `deploy` need the files, `rules`
/// are the rules that make those files:
/// <code>
/// command "update-locks" { do! Solution.lock solution "Release" }
/// command "build"        { do! Solution.build solution "Release" }
/// command "deploy"       { do! Solution.deploy solution "Release" }
/// rules (Solution.rules solution)
/// </code>
/// </summary>
[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module Solution =

    /// A project of the solution as one target sees it (`Solution.project`).
    type Project = {
        Name: string
        Configuration: string
        Framework: string
        /// The project's lock in that configuration, as `Locks` says it.
        LockFile: string
    }

    /// A built file, wherever it lies now (`Solution.projectOf`).
    type OutputFile = {
        Configuration: string
        Framework: string
        /// The name of the file: `App.dll`, `App.xml`, `App.resources.dll`; a folder before it is not looked at.
        File: string
    }

    /// The layout as functions (`Solution.paths`), relative to the project root. Their arguments are in the order
    /// `Import.RecordOptions` and the functions of `Locks` take.
    type Paths = {
        /// The lock of a project: `LockOf name configuration`.
        LockOf: string -> string -> string
        /// The folder a project is built into: `OutOf configuration framework name`.
        OutOf: string -> string -> string -> string
        /// The folder a project runs from: `RunOf configuration framework name`.
        RunOf: string -> string -> string -> string
    }

    let private groups = [ "project"; "configuration"; "framework" ]

    /// Fails when a path of the solution lacks a group it needs or has one it cannot have.
    let private validate (s: Solution) =
        let check (field: string) (pattern: string) (needed: string list) (allowed: string list) =
            let names = PatternAst.Rule.parse pattern |> PatternAst.groupNames
            let fail why = failwithf "Solution.%s = \"%s\": %s" field pattern why
            for n in names do
                if not (List.contains n groups) then
                    fail (sprintf "unknown group (%s:..); a solution knows (project:*), (configuration:*) and (framework:*)" n)
                if not (List.contains n allowed) then
                    fail (sprintf "a lock holds every framework of its project, so (%s:*) cannot be in its path" n)
            for n in needed do
                if not (List.contains n names) then
                    fail (sprintf "the group (%s:*) is missing; without it two builds would write the same file" n)
        check "Locks" s.Locks [ "project"; "configuration" ] [ "project"; "configuration" ]
        check "Outputs" s.Outputs [ "configuration"; "framework" ] groups
        check "Runs" s.Runs groups groups

    let private path (pattern: string) (project: string) (configuration: string) (framework: string) : string =
        PatternAst.formatMatches (Map [ "project", project; "configuration", configuration; "framework", framework ]) pattern

    let private lockOf (s: Solution) project configuration = path s.Locks project configuration ""
    let private outputOf (s: Solution) configuration framework project = path s.Outputs project configuration framework
    let private runOf (s: Solution) configuration framework project = path s.Runs project configuration framework

    let private same (a: string) (b: string) = System.String.Equals (a, b, System.StringComparison.OrdinalIgnoreCase)
    let private full (root: string) (file: string) = Path.GetFullPath(Path.Combine (root, file)).Replace('\\', '/').TrimEnd '/'

    /// A path as the messages show it: relative to the project root when it is below it.
    let private shown (root: string) (file: string) =
        let root, file = full root "." + "/", full root file
        if file.StartsWith (root, System.StringComparison.OrdinalIgnoreCase) then file.Substring root.Length else file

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

    /// The names of the projects, read without depending on the list or the files.
    let private namesIn (root: string) (s: Solution) : string list =
        let (Filelist found) = s.Projects |> toFileList root
        [ for f in found |> List.map File.getSysFileName ->
            if isDescription f then (Description.read f).Name else Path.GetFileNameWithoutExtension f ]

    /// The projects' files with their names: a project file's own name, a description's `name`.
    let private projects (s: Solution) : Recipe<ExecContext, (string * string) list> =
        recipe {
            validate s
            let! (Filelist found) = getFiles s.Projects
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

    // ---- which project builds a file, where the path does not say -----------------------------

    /// What a lock says of a project's output for a framework.
    type private Output = { Project: string; Lock: string; Framework: string; File: string; Assembly: string }

    let private outputsOf (project: string) (lock: string) (doc: Lock.Document) =
        [ for e in doc.Entries -> { Project = project; Lock = lock; Framework = e.Framework; File = Locks.outputName e; Assembly = e.Name } ]

    /// The outputs found in one build (one engine run), by solution and configuration.
    let private indexes =
        System.Runtime.CompilerServices.ConditionalWeakTable<obj, System.Collections.Generic.Dictionary<Fileset * string * string, Output list>> ()

    /// The outputs of every project that has a lock, read once per build and again when `refresh`. Reads without
    /// depending: a target depends on its own lock, or one changed lock would rebuild every project.
    let private index (refresh: bool) (ctx: ExecContext) (root: string) (roots: (string * string) list) (s: Solution) (configuration: string) : Output list =
        let key = s.Projects, s.Locks, configuration
        let indexes = indexes.GetValue (box ctx.Engine, fun _ -> System.Collections.Generic.Dictionary<_, _> (HashIdentity.Structural))
        lock indexes (fun () ->
            match indexes.TryGetValue key with
            | true, known when not refresh -> known
            | _ ->
                let outputs =
                    [ for name in namesIn root s do
                        let lockFile = lockOf s name configuration
                        if File.Exists (full root lockFile) then yield! outputsOf name lockFile (Lock.read roots (full root lockFile)) ]
                indexes.[key] <- outputs
                outputs)

    let private clash (file: string) (projects: string list) =
        sprintf "%s both build '%s'; add (project:*) to Solution.Outputs, or rename one" (projects |> List.map (sprintf "'%s'") |> String.concat " and ") file

    /// The outputs of `outputs` a file belongs to: the assembly itself, its satellite, a file named after it.
    let private belongs (framework: string) (file: string) (outputs: Output list) : Output list =
        let ofFramework = outputs |> List.filter (fun o -> same o.Framework framework)
        let satellite = ".resources.dll"
        match ofFramework |> List.filter (fun o -> same o.File file) with
        | [] when file.EndsWith (satellite, System.StringComparison.OrdinalIgnoreCase) ->
            ofFramework |> List.filter (fun o -> same o.Assembly (file.Substring (0, file.Length - satellite.Length)))
        | [] -> ofFramework |> List.filter (fun o -> same o.Assembly (Path.GetFileNameWithoutExtension file))
        | exact -> exact

    /// The projects of the solution that build `file`.
    let private builders (s: Solution) (configuration: string) (framework: string) (file: string) : Recipe<ExecContext, Output list> =
        recipe {
            let! ctx = getCtx ()
            let! options = getCtxOptions ()
            let! settings = s.Settings
            let! roots = Roots.currentWith settings.Roots
            let find refresh = index refresh ctx options.ProjectRoot roots s configuration |> belongs framework file
            // the locks may have changed since they were read (an import earlier in this run)
            let current (o: Output) =
                let lockFile = full options.ProjectRoot o.Lock
                File.Exists lockFile && outputsOf o.Project o.Lock (Lock.read roots lockFile) |> List.contains o
            match find false with
            | [ one ] when current one -> return [ one ]
            | _ -> return find true
        }

    /// The project the target of the calling rule belongs to: the rule's pattern is made of `Outputs` or `Runs`.
    /// For a script that writes a rule itself:
    /// <code>
    /// solution.Outputs + "/(culture:*)/*.resources.dll" ..> recipe {
    ///     let! p = Solution.project solution
    ///     do! Solution.satellite solution { SatelliteInputs.Default with Resources = translationsOf p.Name } }
    /// </code>
    let project (s: Solution) : Recipe<ExecContext, Project> =
        recipe {
            let! m = matched
            let configuration, framework = m["configuration"], m["framework"]
            match m.TryFind "project" with
            | Some name ->
                return { Name = name; Configuration = configuration; Framework = framework; LockFile = lockOf s name configuration }
            | None ->
                let! options = getCtxOptions ()
                let! target = getTargetFile ()
                let file = shown options.ProjectRoot (File.getSysFileName target)
                let! found = builders s configuration framework (Path.GetFileName file)
                match found with
                | [ o ] -> return { Name = o.Project; Configuration = configuration; Framework = framework; LockFile = o.Lock }
                | [] -> return failwithf "no project of the solution builds '%s'" file
                | several -> return failwith (clash file (several |> List.map (fun o -> o.Project)))
        }

    /// <summary>
    /// The project that builds a file, by the file's name: for a step after the compile (obfuscation, signing,
    /// packaging), where the file lies in a folder of the script's. Looked for in the solution, then in its
    /// `References`. The calling target depends on the lock of the project found.
    /// <code>
    /// let! p = Solution.projectOf solution { Configuration = "Release"; Framework = "net472"; File = "Acme.Chart.dll" }
    /// </code>
    /// </summary>
    let projectOf (s: Solution) (file: OutputFile) : Recipe<ExecContext, Project> =
        let name = Path.GetFileName file.File
        let rec find (solutions: Solution list) : Recipe<ExecContext, Output list> =
            recipe {
                match solutions with
                | [] -> return []
                | first :: others ->
                    let! found = builders first file.Configuration file.Framework name
                    let! found = if List.isEmpty found then find (first.References @ others) else recipe { return found }
                    return found
            }
        recipe {
            let! options = getCtxOptions ()
            let! found = find [ s ]
            match found with
            | [ o ] ->
                do! needFiles (Filelist [ File.make (full options.ProjectRoot o.Lock) ])
                return { Name = o.Project; Configuration = file.Configuration; Framework = file.Framework; LockFile = o.Lock }
            | [] -> return failwithf "no project of the solution builds '%s' for %s in %s" name file.Framework file.Configuration
            | several ->
                return failwithf "%s all build '%s' for %s in %s: its name does not tell the project"
                    (several |> List.map (fun o -> sprintf "'%s'" o.Project) |> String.concat ", ") name file.Framework file.Configuration
        }

    /// <summary>
    /// The layout as functions, for what works beside the solution: an import of the script's own, packaging. A project
    /// of `References` is found there.
    /// <code>
    /// let! paths = Solution.paths solution
    /// let! _ = Import.record { Import.RecordOptions.Default with LockOf = paths.LockOf; OutOf = paths.OutOf } projects
    /// </code>
    /// </summary>
    let paths (s: Solution) : Recipe<ExecContext, Paths> =
        recipe {
            validate s
            let! options = getCtxOptions ()
            let root = options.ProjectRoot
            let names = namesIn root s
            let own (name: string) = names |> List.exists (same name)
            return
                { LockOf = lockIn root own s
                  OutOf = outputIn root own s
                  RunOf = fun configuration framework project ->
                    runOf (owner root own s project configuration |> Option.defaultValue s) configuration framework project }
        }

    /// The settings of a compile: a project's lock is found in the solution and its `References`.
    let private settingsOf (s: Solution) : Recipe<ExecContext, Locks.Settings> =
        recipe {
            let! options = getCtxOptions ()
            let! settings = s.Settings
            return { settings with LockOf = lockIn options.ProjectRoot (fun _ -> false) s }
        }

    /// The recorded paths of referenced projects that are not where `Outputs` puts them: the locks were written for
    /// another layout, and a build would find no rule for the path, or an old file there.
    let private misplaced (root: string) (roots: (string * string) list) (s: Solution) (configuration: string) (lockFile: string) (e: Lock.Entry) =
        let at (project: string) (configuration: string) (framework: string) =
            owner root (fun _ -> false) s project configuration |> Option.map (fun o -> full root (outputOf o configuration framework project))
        let message (path: string) (folder: string) =
            sprintf "the lock '%s' names '%s', but Solution.Outputs puts it in '%s'; update the locks" lockFile (shown root path) (shown root folder)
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
    /// and when a lock was written for other `Outputs`.
    let private locks (s: Solution) (configuration: string) : Recipe<ExecContext, (string * Lock.Document) list> =
        recipe {
            let! named = projects s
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
            let! named = projects s
            let! options = getCtxOptions ()
            let! settings = s.Settings
            let own (name: string) = named |> List.exists (fun (n, _) -> same n name)
            let lockOfAny, outputOfAny = lockIn options.ProjectRoot own s, outputIn options.ProjectRoot own s
            match named |> List.filter (snd >> isDescription >> not) |> List.map snd with
            | [] -> ()
            | files ->
                let options =
                    { Import.RecordOptions.Default with
                        Configurations = [ configuration ]
                        Roots = settings.Roots
                        LockOf = lockOfAny
                        OutOf = outputOfAny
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
    /// when a lock was written for other `Outputs`; builds nothing.
    let check (s: Solution) (configuration: string) : Recipe<ExecContext, unit> =
        recipe {
            let! docs = locks s configuration
            let! settings = s.Settings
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

    /// Makes a folder to run from for every application and test project (`Locks.runs`).
    let deploy (s: Solution) (configuration: string) : Recipe<ExecContext, unit> =
        recipe {
            let! docs = locks s configuration
            do! need
                    [ for name, doc in docs do
                        for e in doc.Entries do
                            if Locks.runs e then yield runOf s configuration e.Framework name + "/" + RunFolder.Manifest ]
        }

    /// The recipe of a rule over `solution.Outputs + "/*.dll"` (or `.exe`): the assembly from its lock.
    let compile (s: Solution) : Recipe<ExecContext, unit> =
        recipe {
            let! p = project s
            let! settings = settingsOf s
            do! Locks.compile settings p.LockFile p.Framework
        }

    /// The recipe of a rule over `solution.Outputs + "/*.xml"`: the XML docs written with the assembly.
    let doc (s: Solution) : Recipe<ExecContext, unit> =
        recipe {
            let! p = project s
            let! settings = settingsOf s
            do! Locks.doc settings p.LockFile p.Framework
        }

    /// The recipe of a rule over `solution.Outputs + "/*/*.resources.dll"`: a satellite assembly of the lock's
    /// resources and those of `inputs`.
    let satellite (s: Solution) (inputs: SatelliteInputs) : Recipe<ExecContext, unit> =
        recipe {
            let! p = project s
            let! settings = settingsOf s
            do! Locks.satellite settings p.LockFile p.Framework inputs
        }

    /// The recipe of a rule over `solution.Runs + "/" + RunFolder.Manifest`: the folder of that file, with
    /// the project's outputs, its references and packages (`Locks.runFolderWith`), placed as `RunMode` says.
    let runFolder (s: Solution) : Recipe<ExecContext, unit> =
        recipe {
            let! p = project s
            let! options = getCtxOptions ()
            let! settings = s.Settings
            let own = same p.Name
            do! Locks.runFolderWith settings.Roots s.RunMode (lockIn options.ProjectRoot own s) (outputIn options.ProjectRoot own s)
                    p.Configuration p.Framework p.Name
        }

    /// <summary>
    /// The rules of the solution's files: assemblies, their XML docs, satellite assemblies, run folders. To
    /// change one, write the rules out instead:
    /// <code>
    /// solution.Outputs + "/*.dll" ..> Solution.compile solution
    /// solution.Outputs + "/*.exe" ..> Solution.compile solution
    /// solution.Outputs + "/*.xml" ..> Solution.doc solution
    /// solution.Outputs + "/*/*.resources.dll" ..> Solution.satellite solution SatelliteInputs.Default
    /// solution.Runs + "/" + RunFolder.Manifest ..> Solution.runFolder solution
    /// </code>
    /// A path with a wrong or missing group fails here, when the script starts.
    /// </summary>
    let rules (s: Solution) : Rule<ExecContext> list =
        validate s
        [ s.Outputs + "/*.dll" ..> compile s
          s.Outputs + "/*.exe" ..> compile s
          s.Outputs + "/*.xml" ..> doc s
          s.Outputs + "/*/*.resources.dll" ..> satellite s SatelliteInputs.Default
          s.Runs + "/" + RunFolder.Manifest ..> runFolder s ]
