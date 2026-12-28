namespace Xake.Hermetic.Dotnet

open System.IO

open Xake
open Xake.Dotnet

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
    /// Their rules are not part of `Solution.rules` of this one.
    References: Solution list
    /// How the files of a publish folder are placed.
    PublishMode: RunFolder.Mode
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
          PublishMode = RunFolder.Clone }

/// <summary>
/// A build of a `Solution` from its locks. `lock` writes them, `build` and `publish` need the files, `rules`
/// are the rules that make those files:
/// <code>
/// command "update-locks" { do! Solution.lock solution "Release" }
/// command "build"        { do! Solution.build solution "Release" }
/// command "publish"      { do! Solution.publish solution "Release" }
/// rules (Solution.rules solution)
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

    /// The rule patterns of the solution's files (`Solution.patterns`).
    type Patterns = {
        /// An assembly, `.dll` or `.exe`: the groups `file` and `ext` besides those of the path.
        Assembly: string
        /// The XML docs beside an assembly: the group `file`.
        Docs: string
        /// A satellite assembly: the groups `culture` and `file`.
        Satellite: string
        /// The manifest of a publish folder.
        Publish: string
    }

    let private same (a: string) (b: string) = System.String.Equals (a, b, System.StringComparison.OrdinalIgnoreCase)
    let private names = [ "project"; "configuration"; "framework" ]
    let private nameInPath = System.Text.RegularExpressions.Regex @"\$\(([^()]*)\)"

    /// `text` with `value` in place of each name; `fail` says what is wrong with a name it does not know and with a group of
    /// a rule pattern where a name belongs.
    let private substitute (fail: string -> string) (value: string -> string) (text: string) =
        for n in names do
            if text.Contains ("(" + n + ":") then failwith (fail (sprintf "write $(%s) instead of the group (%s:..)" n n))
        nameInPath.Replace (text, fun m ->
            let n = m.Groups.[1].Value
            if not (List.contains n names) then
                failwith (fail (sprintf "unknown name $(%s); a path knows $(project), $(configuration) and $(framework)" n))
            value n)

    let private masks = System.Collections.Concurrent.ConcurrentDictionary<string * string list, string> (HashIdentity.Structural)

    /// The rule pattern of a path: a group in place of each name.
    let private maskOf (what: string) (configurations: string list) (text: string) : string =
        masks.GetOrAdd ((text, configurations), fun _ ->
            text |> substitute (sprintf "%s = \"%s\": %s" what text) (function
                | "configuration" ->
                    match configurations with
                    | [ one ] -> sprintf "(configuration:%s)" one
                    | several -> sprintf "(configuration:{%s})" (String.concat "," several)
                | n -> sprintf "(%s:*)" n))

    let private fill (what: string) (s: Solution) (text: string) project configuration framework : string =
        maskOf what s.Configurations text
        |> PatternAst.formatMatches (Map [ "project", project; "configuration", configuration; "framework", framework ])

    let private lockOf (s: Solution) project configuration = fill "Solution.Lock" s s.Lock project configuration ""
    let private outputOf (s: Solution) configuration framework project = fill "Solution.Output" s s.Output project configuration framework
    let private publishOf (s: Solution) configuration framework project = fill "Solution.Publish" s s.Publish project configuration framework

    /// Fails when a path of the solution lacks a name it needs or has one it cannot have, or a group of the script's own, which
    /// `patterns` alone may have (`ownGroups`).
    let private validate (ownGroups: bool) (s: Solution) =
        if List.isEmpty s.Configurations then failwith "Solution.Configurations is empty; name at least one"
        for c in s.Configurations do
            if not (System.Text.RegularExpressions.Regex.IsMatch (c, @"^[\w.\-]+$")) then
                failwithf "Solution.Configurations: '%s' is not a name of a configuration" c
        let check (field: string) (text: string) (needed: string list) (allowed: string list) =
            let what = "Solution." + field
            let fail why = failwithf "%s = \"%s\": %s" what text why
            let groups = maskOf what s.Configurations text |> PatternAst.Rule.parse |> PatternAst.groupNames
            for n in groups do
                if List.contains n names then
                    if not (List.contains n allowed) then
                        fail (sprintf "a lock holds every framework of its project, so $(%s) cannot be in its path" n)
                elif not ownGroups then
                    fail (sprintf "the group (%s:..) is for Solution.patterns; here a value belongs in its place" n)
            for n in needed do
                if not (List.contains n groups) then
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
        let mask = maskOf "Solution.path" [ values.Configuration ] text
        for n in mask |> PatternAst.Rule.parse |> PatternAst.groupNames do
            if not (List.contains n names) then failwithf "Solution.path \"%s\": the group (%s:..) has no value" text n
        mask |> PatternAst.formatMatches (Map [ "project", values.Project; "configuration", values.Configuration; "framework", values.Framework ])

    /// <summary>
    /// The rule patterns of the solution's files, for a script that writes the rules itself. One rule serves many variants of a
    /// solution (brands, editions): give a group where the variant's name goes, and take the variant out in the rule.
    /// <code>
    /// let variants = Map [ for b in [ "acme"; "globex" ] -> b, solutionOf b ]
    /// let files = Solution.patterns (solutionOf "(brand:{acme,globex})")
    /// files.Assembly ..> recipe {
    ///     let! m = matched
    ///     do! Solution.compile variants[m["brand"]] }
    /// </code>
    /// </summary>
    let patterns (s: Solution) : Patterns =
        validate true s
        let output = maskOf "Solution.Output" s.Configurations s.Output
        { Assembly = output + "/(file:*).(ext:{dll,exe})"
          Docs = output + "/(file:*).xml"
          Satellite = output + "/(culture:*)/(file:*).resources.dll"
          Publish = maskOf "Solution.Publish" s.Configurations s.Publish + "/" + RunFolder.Manifest }

    let private full (root: string) (file: string) = Path.GetFullPath(Path.Combine (root, file)).Replace('\\', '/').TrimEnd '/'

    /// A path as the messages show it: relative to the project root when it is below it.
    let private shown (root: string) (file: string) =
        let root, file = full root "." + "/", full root file
        if file.StartsWith (root, System.StringComparison.OrdinalIgnoreCase) then file.Substring root.Length else file

    // ---- the projects -------------------------------------------------------------------------

    /// A project of a solution and where it has its files.
    [<Sealed>]
    type Project internal (name: string, file: string, folder: string, facts: Result<string * string list, string>,
                           lockOf: string -> string, outputOf: string -> string -> string, publishOf: string -> string -> string) =
        let known pick = match facts with Ok f -> pick f | Result.Error why -> failwith why
        /// What `$(project)` stands for: the project file's name without its extension, or a description's `name`.
        member _.Name = name
        /// The file `Solution.Projects` found: the project file or the description.
        member _.File = file
        /// The folder of the project, that of its project file.
        member _.Folder = folder
        /// The name of the assembly, without an extension. Fails for a project file without a lock.
        member _.Assembly : string = known fst
        /// The frameworks the project is built for. Fails for a project file without a lock.
        member _.Frameworks : string list = known snd
        /// The lock in a configuration, relative to the project root.
        member _.Lock (configuration: string) : string = lockOf configuration
        /// The folder the project is built into.
        member _.Output (configuration: string) (framework: string) : string = outputOf configuration framework
        /// The folder the project runs from.
        member _.Publish (configuration: string) (framework: string) : string = publishOf configuration framework
        override _.ToString () = name

    /// What the target of a rule is (`Solution.target`).
    type Target = { Project: Project; Configuration: string; Framework: string }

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
    let private projects (s: Solution) : Recipe<ExecContext, (string * string) list> =
        recipe {
            validate false s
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

    /// The project of a file of `Projects`, with what its lock (in `configuration`, else in the first one that has it) or its
    /// description says. The calling target depends on what is read.
    let private describe (s: Solution) (configuration: string option) (name: string) (file: string) : Recipe<ExecContext, Project> =
        recipe {
            let! options = getCtxOptions ()
            let root = options.ProjectRoot
            let! settings = s.Settings
            let lockFile =
                Option.toList configuration @ s.Configurations |> List.map (lockOf s name) |> List.tryFind (fun l -> File.Exists (full root l))
            let! entries =
                match lockFile with
                | Some l -> recipe {
                    let! doc = Lock.loadWith settings.Roots l
                    return doc.Entries }
                | None -> recipe { return [] }
            let! description =
                if isDescription file then recipe {
                    let! d = Description.load file
                    return Some d }
                else recipe { return None }
            let projectFile =
                match entries, description with
                | e :: _, _ when e.Evaluation.Project <> "" -> e.Evaluation.Project
                | _, Some d -> Path.Combine (Path.GetDirectoryName file, d.Project)
                | _ -> file
            let facts =
                match entries, description with
                | e :: _, _ -> Ok (e.Name, entries |> List.map (fun e -> e.Framework) |> List.distinct)
                | [], Some d -> Ok (defaultArg d.AssemblyName d.Name, d.Frameworks)
                | [], None -> Result.Error (sprintf "'%s' has no lock yet ('%s'), so its assembly and frameworks are not known; update the locks" name (lockOf s name s.Configurations.Head))
            return
                Project (name, file.Replace ('\\', '/'), full root (Path.GetDirectoryName (full root projectFile)), facts,
                         (fun c -> configured s c; lockOf s name c),
                         (fun c f -> configured s c; outputOf s c f name),
                         (fun c f -> configured s c; publishOf s c f name))
        }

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
    /// The project of that name, in the solution or its `References`: its files, folder, assembly and frameworks.
    /// <code>
    /// let! p = Solution.project solution "App"
    /// do! need [ p.Output "Release" "net8.0" + "/" + p.Assembly + ".dll" ]
    /// </code>
    /// </summary>
    let project (s: Solution) (name: string) : Recipe<ExecContext, Project> =
        recipe {
            validate false s
            let! found = firstOf (fun s -> fileOf s name) [ s ]
            match found with
            | None -> return failwithf "no project '%s' in the solution or its References" name
            | Some (s, (name, file)) ->
                let! p = describe s None name file
                return p
        }

    /// Where a target of a rule over `Output` or `Publish` belongs.
    type private At = { Name: string; Configuration: string; Framework: string; LockFile: string }

    let private targetAt (s: Solution) : Recipe<ExecContext, At> =
        recipe {
            validate false s
            let! m = matched
            let configuration, framework = m["configuration"], m["framework"]
            configured s configuration
            match m.TryFind "project" with
            | Some name ->
                return { Name = name; Configuration = configuration; Framework = framework; LockFile = lockOf s name configuration }
            | None ->
                let! options = getCtxOptions ()
                let! target = getTargetFile ()
                let file = shown options.ProjectRoot (File.getSysFileName target)
                let! found = builders s configuration framework (Path.GetFileName file)
                match found with
                | [ o ] -> return { Name = o.Name; Configuration = configuration; Framework = framework; LockFile = o.LockFile }
                | [] -> return failwithf "no project of the solution builds '%s'" file
                | several -> return failwith (clash file (several |> List.map (fun o -> o.Name)))
        }

    /// <summary>
    /// What the target of the calling rule is; the rule's pattern is one of `patterns`. For a script that writes a
    /// rule itself:
    /// <code>
    /// (Solution.patterns solution).Satellite ..> recipe {
    ///     let! t = Solution.target solution
    ///     do! Solution.satellite solution { SatelliteInputs.Default with Resources = translationsOf t.Project.Name } }
    /// </code>
    /// </summary>
    let target (s: Solution) : Recipe<ExecContext, Target> =
        recipe {
            let! at = targetAt s
            let! found = fileOf s at.Name
            match found with
            | None -> return failwithf "no project '%s' in the solution" at.Name
            | Some (name, file) ->
                let! p = describe s (Some at.Configuration) name file
                return { Project = p; Configuration = at.Configuration; Framework = at.Framework }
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
        recipe {
            validate false s
            configured s file.Configuration
            let! found =
                [ s ] |> firstOf (fun s -> recipe {
                    let! found = builders s file.Configuration file.Framework name
                    return if List.isEmpty found then None else Some found })
            match found with
            | Some (s, [ o ]) ->
                let! p = project { s with References = [] } o.Name
                let! p = describe s (Some file.Configuration) o.Name p.File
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
    /// all of `Configurations`, unless the script names fewer.
    /// <code>
    /// let! options = Solution.importOptions solution
    /// let! _ = Import.record { options with Properties = [ "Brand", "Acme" ]; VersionToken = true } files
    /// </code>
    /// </summary>
    let importOptions (s: Solution) : Recipe<ExecContext, Import.RecordOptions> =
        recipe {
            validate false s
            let! settings = s.Settings
            let! lockOf, outOf = placesOf s
            return
                { Import.RecordOptions.Default with
                    Configurations = s.Configurations; Roots = settings.Roots; LockOf = lockOf; OutOf = outOf }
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
            configured s configuration
            let! named = projects s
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
            // the lock's mask with any project: `*` in place of the group
            let any = (maskOf "Solution.Lock" [ configuration ] s.Lock).Replace("(project:*)", "*").Replace (sprintf "(configuration:%s)" configuration, configuration)
            let (Filelist found) = !! any |> toFileList options.ProjectRoot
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

    // ---- the rules ----------------------------------------------------------------------------

    /// The recipe of a rule over `patterns.Assembly`: the assembly from its lock.
    let compile (s: Solution) : Recipe<ExecContext, unit> =
        recipe {
            let! at = targetAt s
            let! settings = settingsOf s
            do! Locks.compile settings at.LockFile at.Framework
        }

    /// The recipe of a rule over `patterns.Docs`: the XML docs written with the assembly.
    let doc (s: Solution) : Recipe<ExecContext, unit> =
        recipe {
            let! at = targetAt s
            let! settings = settingsOf s
            do! Locks.doc settings at.LockFile at.Framework
        }

    /// The recipe of a rule over `patterns.Satellite`: a satellite assembly of the lock's resources and those of `inputs`.
    let satellite (s: Solution) (inputs: SatelliteInputs) : Recipe<ExecContext, unit> =
        recipe {
            let! at = targetAt s
            let! settings = settingsOf s
            do! Locks.satellite settings at.LockFile at.Framework inputs
        }

    /// The recipe of a rule over `patterns.Publish`: the folder of that file, with the project's outputs, its
    /// references and packages (`Locks.runFolderWith`), placed as `PublishMode` says.
    let publishFolder (s: Solution) : Recipe<ExecContext, unit> =
        recipe {
            let! at = targetAt s
            let! options = getCtxOptions ()
            let! settings = s.Settings
            let own = same at.Name
            do! Locks.runFolderWith settings.Roots s.PublishMode (lockIn options.ProjectRoot own s) (outputIn options.ProjectRoot own s)
                    at.Configuration at.Framework at.Name
        }

    /// <summary>
    /// The rules of the solution's files: assemblies, their XML docs, satellite assemblies, publish folders. To
    /// change one, write the rules out instead:
    /// <code>
    /// let files = Solution.patterns solution
    /// files.Assembly  ..> Solution.compile solution
    /// files.Docs      ..> Solution.doc solution
    /// files.Satellite ..> Solution.satellite solution SatelliteInputs.Default
    /// files.Publish   ..> Solution.publishFolder solution
    /// </code>
    /// A path with a wrong or missing name fails here, when the script starts.
    /// </summary>
    let rules (s: Solution) : Rule<ExecContext> list =
        validate false s
        let files = patterns s
        [ files.Assembly ..> compile s
          files.Docs ..> doc s
          files.Satellite ..> satellite s SatelliteInputs.Default
          files.Publish ..> publishFolder s ]
