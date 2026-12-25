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
    /// The folder an assembly is built into.
    Outputs: string
    /// The folder an application or a test project runs from.
    Runs: string
    /// Extra roots, versions and compiler options. Its `LockOf` is not read: `Locks` says it.
    Settings: Locks.Settings
} with
    /// No projects; the paths of the example above.
    static member Default =
        { Projects = Fileset.Empty
          Locks = "locks/(project:*)/(configuration:*).json"
          Outputs = "out/(configuration:*)/(framework:*)/(project:*)"
          Runs = "run/(configuration:*)/(framework:*)/(project:*)"
          Settings = Locks.Settings.Default }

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

    let private groups = [ "project"; "configuration"; "framework" ]

    /// Fails when a path of the solution lacks a group it needs or has one it cannot have.
    let private validate (s: Solution) =
        let check (field: string) (pattern: string) (needed: string list) =
            let names = PatternAst.Rule.parse pattern |> PatternAst.groupNames
            let fail why = failwithf "Solution.%s = \"%s\": %s" field pattern why
            for n in names do
                if not (List.contains n groups) then
                    fail (sprintf "unknown group (%s:..); a solution knows (project:*), (configuration:*) and (framework:*)" n)
                if not (List.contains n needed) then
                    fail (sprintf "a lock holds every framework of its project, so (%s:*) cannot be in its path" n)
            for n in needed do
                if not (List.contains n names) then
                    fail (sprintf "the group (%s:*) is missing; without it two builds would write the same file" n)
        check "Locks" s.Locks [ "project"; "configuration" ]
        check "Outputs" s.Outputs groups
        check "Runs" s.Runs groups

    let private path (pattern: string) (project: string) (configuration: string) (framework: string) : string =
        PatternAst.formatMatches (Map [ "project", project; "configuration", configuration; "framework", framework ]) pattern

    let private lockOf (s: Solution) project configuration = path s.Locks project configuration ""
    let private outputOf (s: Solution) configuration framework project = path s.Outputs project configuration framework
    let private runOf (s: Solution) configuration framework project = path s.Runs project configuration framework

    let private isDescription (file: string) = Path.GetFileName file = Description.FileName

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

    /// The projects' locks, read; a missing one fails, all of them named.
    let private locks (s: Solution) (configuration: string) : Recipe<ExecContext, (string * Lock.Document) list> =
        recipe {
            let! named = projects s
            let! options = getCtxOptions ()
            let missing = named |> List.filter (fun (n, _) -> not (File.Exists (Path.Combine (options.ProjectRoot, lockOf s n configuration))))
            if not (List.isEmpty missing) then
                failwithf "no %s lock for %s; update the locks (Solution.lock) and commit them" configuration
                    (missing |> List.map (fun (n, _) -> sprintf "'%s' ('%s')" n (lockOf s n configuration)) |> String.concat ", ")
            let docs = ResizeArray<string * Lock.Document> ()
            for name, _ in named do
                let! doc = Lock.loadWith s.Settings.Roots (lockOf s name configuration)
                docs.Add (name, doc)
            return List.ofSeq docs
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
            match named |> List.filter (snd >> isDescription >> not) |> List.map snd with
            | [] -> ()
            | files ->
                let options =
                    { Import.RecordOptions.Default with
                        Configurations = [ configuration ]
                        Roots = s.Settings.Roots
                        LockOf = lockOf s
                        OutOf = outputOf s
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
                do! Locks.generateWith s.Settings.Roots (lockOf s) (outputOf s) configuration f
        }

    /// Fails when a project has no lock or a stale one, naming what changed; builds nothing.
    let check (s: Solution) (configuration: string) : Recipe<ExecContext, unit> =
        recipe {
            let! docs = locks s configuration
            do! Locks.checkWith s.Settings.Roots [ for name, _ in docs -> lockOf s name configuration ]
        }

    /// Builds every project of the solution from its lock, with its satellite assemblies: needs
    /// the outputs `rules` make. Nothing but the locks and the list of projects is read.
    let build (s: Solution) (configuration: string) : Recipe<ExecContext, unit> =
        recipe {
            let! docs = locks s configuration
            do! Locks.fetchAhead configuration (List.map snd docs)
            let targets = ResizeArray<string> ()
            for name, doc in docs do
                for e in doc.Entries do
                    let folder = outputOf s configuration e.Framework name
                    targets.Add (folder + "/" + Locks.outputName e)
                    let! satellites = Locks.satellitesOf s.Settings (lockOf s name configuration) e.Framework folder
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

    let private matchedProject (run: string -> string -> string -> Recipe<ExecContext, unit>) : Recipe<ExecContext, unit> =
        recipe {
            let! m = matched
            do! run m["project"] m["configuration"] m["framework"]
        }

    /// The recipe of a rule over `solution.Outputs + "/*.dll"` (or `.exe`): the assembly from its lock.
    let compile (s: Solution) : Recipe<ExecContext, unit> =
        matchedProject (fun project configuration framework ->
            Locks.compile { s.Settings with LockOf = lockOf s } (lockOf s project configuration) framework)

    /// The recipe of a rule over `solution.Runs + "/" + RunFolder.Manifest`: the folder of that file, with
    /// the project's outputs, its references and packages (`Locks.runFolderWith`, by clones or copies).
    let runFolder (s: Solution) : Recipe<ExecContext, unit> =
        matchedProject (fun project configuration framework ->
            Locks.runFolderWith s.Settings.Roots RunFolder.Clone (lockOf s) (outputOf s) configuration framework project)

    /// <summary>
    /// The rules of the solution's files: assemblies, their XML docs, satellite assemblies, run folders. To
    /// change one, write the rules out instead:
    /// <code>
    /// solution.Outputs + "/*.dll" ..> Solution.compile solution
    /// solution.Runs + "/" + RunFolder.Manifest ..> Solution.runFolder solution
    /// </code>
    /// A path with a wrong or missing group fails here, when the script starts.
    /// </summary>
    let rules (s: Solution) : Rule<ExecContext> list =
        validate s
        [ s.Outputs + "/*.dll" ..> compile s
          s.Outputs + "/*.exe" ..> compile s
          s.Outputs + "/*.xml" ..> matchedProject (fun project configuration framework ->
            Locks.doc s.Settings (lockOf s project configuration) framework)
          s.Outputs + "/*/*.resources.dll" ..> matchedProject (fun project configuration framework ->
            Locks.satellite s.Settings (lockOf s project configuration) framework SatelliteInputs.Default)
          s.Runs + "/" + RunFolder.Manifest ..> runFolder s ]
