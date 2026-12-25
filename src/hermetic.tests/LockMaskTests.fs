namespace Tests

open System.IO
open NUnit.Framework

open Xake
open Xake.Dotnet
open Xake.Hermetic.Dotnet

/// Masks in the locks of plain `csc { src; lock }` and `fsc { src; lock }` blocks, and what a
/// compile depends on: the source and resource masks, the lock.
[<TestFixture("plain"); TestFixture("Foo (x86)[1]")>]
type ``Lock masks``(folder: string) =
    inherit XakeTestBase("lock-masks")

    let mutable root = ""

    let write (file: string) (text: string) =
        Directory.CreateDirectory (Path.GetDirectoryName (root </> file)) |> ignore
        File.WriteAllText (root </> file, text)
    let cs (name: string) = sprintf "public class %s {}\n" name

    let typeNames (path: string) =
        use stream = File.OpenRead (root </> path)
        use pe = new System.Reflection.PortableExecutable.PEReader (stream)
        let md = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader pe
        [ for h in md.TypeDefinitions -> md.GetString (md.GetTypeDefinition h).Name ]
        |> List.filter (fun n -> n.Length <= 2) |> List.distinct |> List.sort

    /// Files written within one clock tick of the last build would look unchanged.
    let tick () = System.Threading.Thread.Sleep 20

    [<SetUp>]
    member _.Folder() =
        root <- Path.GetFullPath ("masks" </> folder </> TestContext.CurrentContext.Test.ID)
        if Directory.Exists root then Directory.Delete (root, true)
        Directory.CreateDirectory root |> ignore

    member private x.Run (label: string) (vars: (string * string) list) (goals: string list) (rs: Rule<ExecContext> list) =
        xake {x.TestOptions with ProjectRoot = root; DbFileName = root </> ".xake"; FileLog = root </> (label + ".log"); ThrowOnError = true; ScriptVars = (if List.isEmpty vars then [ "CI", "off" ] else vars); FileLogLevel = Loud} {
            want goals
            rules rs
        }
        tick ()

    member private x.Resolve (sources: Fileset) =
        let mutable result = None
        // nothing it depends on changes between two filesets: from a clean database each time
        File.Delete (root </> ".xake")
        x.Run "resolve" [] [ "resolve" ] [ "resolve" => recipe {
            let! c = csc { targetfwk "netstandard2.0"; target Library; src sources; out (File.make (root </> "out/r.dll")); resolve }
            result <- Some c } ]
        result.Value

    static member Lib (sources: Fileset) = csc { targetfwk "netstandard2.0"; target Library; grefs [ "netstandard.dll" ]; src sources; lock "locks/app.json" }

    /// Every way to write a fileset gives masks that name the same files in the same order.
    [<Test>]
    member x.``the masks of a fileset name its files, in its order``() =
        for f in [ "src/A.cs"; "src/a/B.cs"; "src/a/b/C.cs"; "src/a.b/D.cs"; "src/obj/G.cs"; "gen/E.cs"; "gen/x/F.g.cs"; "p (1)/H.cs"; "Top.cs" ] do write f (cs "X")
        let filesets =
            [ "relative", !! "src/*.cs", [ "src/*.cs" ]
              "deep with excludes", (!! "src/**/*.cs" -- "src/obj/**/*" ++ "gen/*.cs"), [ "src/**/*.cs"; "!src/obj/**/*"; "gen/*.cs" ]
              "an exclude brought back", (!! "src/**/*.cs" -- "src/a/**/*" ++ "src/a/b/*.cs"), [ "src/**/*.cs"; "!src/a/**/*"; "src/a/b/*.cs" ]
              "exclude by name", (!! "**/*.cs" -- "**/*.g.cs"), [ "**/*.cs"; "!**/*.g.cs" ]
              "base folder", (Fileset.(~+) (root </> "src") ++ "a/**/*.cs" -- "../src/a/b/*.cs" ++ "../gen/*.cs"), [ "src/a/**/*.cs"; "!src/a/b/*.cs"; "gen/*.cs" ]
              "absolute", !! (PatternAst.escapePath root + "/gen/**/*.cs"), [ "gen/**/*.cs" ]
              "joined, a file among the masks", (!! "Top.cs" + !! "gen/*.cs" + !! "src/{a,obj}/*.cs"), [ "Top.cs"; "gen/*.cs"; "src/{a,obj}/*.cs" ]
              "class", !! "src/[AZ].cs", [ "src/[AZ].cs" ]
              "escaped", !! @"p \(1\)/*.cs", [ @"p \(1\)/*.cs" ] ]
        let slashed (s: string) = s.Replace ('\\', '/')
        for name, fileset, expected in filesets do
            let c = x.Resolve fileset
            Assert.That(c.Sources, Is.Not.Empty, name)
            let relative (mask: string) =
                if mask.StartsWith "!" then "!" + mask.Substring (1 + (slashed root).Length + 1) else mask.Substring ((slashed root).Length + 1)
            Assert.That(c.Masks |> List.map relative, Is.EqualTo expected, name)
            // through a lock and back: what a machine that has only the lock compiles
            let roots = Roots.builtin root
            let text = Lock.format roots { Configuration = ""; Properties = []; Entries = [ Lock.ofCsc c ] }
            for mask in expected do
                let line = if mask.StartsWith "!" then "!$(ProjectRoot)/" + mask.Substring 1 else "$(ProjectRoot)/" + mask
                Assert.That(text, Does.Contain (line.Replace (@"\", @"\\")), name)
            let read = (Lock.entry "r" (Lock.parse roots text)).Compilation
            let (Filelist files) = (MaskText.filesetOf (MaskText.ofSources (slashed root) read.Sources)).Value |> toFileList root
            Assert.That(files |> List.map (fun f -> slashed f.Name), Is.EqualTo (c.Sources |> List.map slashed), name)
            Assert.That(Lock.diff (Lock.ofCompilation read) (Lock.ofCsc c), Is.Empty, name)

    /// A base folder beside the project root, with reserved characters of its own.
    [<Test>]
    member x.``masks outside the project root``() =
        let sibling = Path.GetFullPath (root </> ".." </> "Sib (x86)[2]")
        Directory.CreateDirectory sibling |> ignore
        File.WriteAllText (sibling </> "S.cs", cs "S")
        for fileset in [ Fileset.(~+) sibling ++ "*.cs"; !! (PatternAst.escapePath sibling + "/*.cs"); !! @"../Sib \(x86\)\[2\]/*.cs" ] do
            let c = x.Resolve fileset
            Assert.That(c.Sources |> List.map Path.GetFileName, Is.EqualTo [ "S.cs" ])
            let roots = Roots.builtin root
            let text = Lock.format roots { Configuration = ""; Properties = []; Entries = [ Lock.ofCsc c ] }
            let read = (Lock.entry "r" (Lock.parse roots text)).Compilation
            let (Filelist files) = (MaskText.filesetOf (MaskText.ofSources (root.Replace ('\\', '/')) read.Sources)).Value |> toFileList root
            Assert.That(files |> List.map File.getFileName, Is.EqualTo [ "S.cs" ])

    [<Test>]
    member x.``a list of files stays a list``() =
        for n in [ "B"; "A" ] do write (sprintf "src/%s.cs" n) (cs n)
        let c = x.Resolve (!! "src/B.cs" ++ "src/A.cs")
        Assert.That(c.Masks, Is.Empty)
        Assert.That(c.Sources |> List.map Path.GetFileName, Is.EqualTo [ "B.cs"; "A.cs" ])

    /// The point of it all: files come and go, the target follows, the lock does not change; CI
    /// takes the committed lock.
    [<Test; Category("Integration")>]
    member x.``files added, renamed and removed under a mask, C# and F#``() =
        write "src/A.cs" (cs "A")
        write "fs/a.fs" "module A\nlet x = 1\n"
        let build label vars =
            x.Run label vars [ "out/app.dll"; "out/lib.dll" ]
                [ "out/app.dll" ..> ``Lock masks``.Lib (!! "src/**/*.cs")
                  "out/lib.dll" ..> fsc { targetfwk "netstandard2.0"; target Library; src (!! "fs/*.fs"); lock "locks/lib.json" } ]
        let locks () = [ for n in [ "app"; "lib" ] -> File.ReadAllText (root </> "locks" </> n + ".json") ]
        build "record" []
        let recorded = locks ()
        Assert.That(recorded.[0], Does.Contain "\"$(ProjectRoot)/src/**/*.cs\"")
        Assert.That(recorded.[1], Does.Contain "\"$(ProjectRoot)/fs/*.fs\"")
        let check label vars app lib =
            build label vars
            Assert.That(typeNames "out/app.dll", Is.EqualTo app, label)
            for m in lib do Assert.That(typeNames "out/lib.dll", Does.Contain m, label)
            Assert.That(locks (), Is.EqualTo recorded, label)
        write "src/sub/B.cs" (cs "B")
        write "fs/b.fs" "module B\nlet y = A.x\n"
        check "added" [] [ "A"; "B" ] [ "A"; "B" ]
        File.Move (root </> "src/sub/B.cs", root </> "src/B1.cs")
        check "renamed" [] [ "A"; "B" ] [ "A"; "B" ]
        File.Delete (root </> "src/B1.cs")
        check "removed" [] [ "A" ] [ "A"; "B" ]
        // a clean checkout on CI, with a file the lock was recorded without
        write "src/C.cs" (cs "C")
        Directory.Delete (root </> "out", true)
        File.Delete (root </> ".xake")
        check "ci" [ "CI", "on" ] [ "A"; "C" ] [ "A"; "B" ]

    /// An F# description with a mask among its sources: the lock keeps it, as for C#.
    [<Test; Category("Integration")>]
    member x.``masks in the sources of an F# description``() =
        write "fs/a.fs" "module A\nlet x = 1\n"
        write "fs/skip.fs" "not F#"
        write "fs/xake.project.json" """{ "name": "L", "project": "L.fsproj", "language": "fsharp", "kind": "library", "frameworks": ["netstandard2.0"], "sources": ["*.fs", "!skip.fs"] }"""
        let build label =
            x.Run label [] [ "out/lib.dll" ] [ "out/lib.dll" ..> fsc { targetfwk "netstandard2.0"; project "fs/xake.project.json"; lock "locks/lib.json" } ]
            typeNames "out/lib.dll"
        Assert.That(build "record", Does.Contain "A")
        let text = File.ReadAllText (root </> "locks/lib.json")
        Assert.That(text, Does.Contain "\"$(ProjectRoot)/fs/*.fs\"")
        write "fs/b.fs" "module B\nlet y = A.x\n"
        Assert.That(build "added", Does.Contain "B")
        Assert.That(File.ReadAllText (root </> "locks/lib.json"), Is.EqualTo text)

    [<Test; Category("Integration")>]
    member x.``another mask in the script is a drift``() =
        write "src/A.cs" (cs "A")
        x.Run "record" [] [ "out/app.dll" ] [ "out/app.dll" ..> ``Lock masks``.Lib (!! "src/*.cs") ]
        File.Delete (root </> "out/app.dll")
        let e = Assert.Throws<XakeException>(fun () ->
            x.Run "drift" [] [ "out/app.dll" ] [ "out/app.dll" ..> ``Lock masks``.Lib (!! "src/**/*.cs") ])
        Assert.That(e.Data0, Does.Contain "- $(ProjectRoot)/src/*.cs")
        Assert.That(e.Data0, Does.Contain "+ $(ProjectRoot)/src/**/*.cs")

    /// A lock written before the masks: the files. It gates by the files, as it did.
    [<Test; Category("Integration")>]
    member x.``a lock with the files is compared by the files``() =
        write "src/A.cs" (cs "A")
        let build label = x.Run label [] [ "out/app.dll" ] [ "out/app.dll" ..> ``Lock masks``.Lib (!! "src/*.cs") ]
        build "record"
        let path = root </> "locks/app.json"
        let old = File.ReadAllText(path).Replace ("$(ProjectRoot)/src/*.cs", "$(ProjectRoot)/src/A.cs")
        File.WriteAllText (path, old)
        File.Delete (root </> "out/app.dll")
        build "old"
        Assert.That(typeNames "out/app.dll", Is.EqualTo [ "A" ])
        Assert.That(File.ReadAllText path, Is.EqualTo old)
        write "src/B.cs" (cs "B")
        let e = Assert.Throws<XakeException>(fun () -> build "old-added")
        Assert.That(e.Data0, Does.Contain "+ $(ProjectRoot)/src/B.cs")

    /// `resolve` carries the masks, so the explicit functions need nothing new; and a lock compiles
    /// by itself, without the block.
    [<Test; Category("Integration")>]
    member x.``record, verify and compile``() =
        write "src/A.cs" (cs "A")
        let app = csc { targetfwk "netstandard2.0"; target Library; grefs [ "netstandard.dll" ]; src (!! "src/*.cs"); out (File.make (root </> "out/app.dll")); resolve }
        let mutable diff = [ "not run" ]
        let rs =
            [ "update" => recipe {
                let! c = app
                do! Lock.record "locks/app.json" (Lock.Compilation.Csc c) }
              "verify" => recipe {
                let! c = app
                let! d = Lock.verify "locks/app.json" (Lock.Compilation.Csc c)
                diff <- d }
              "replay" => recipe {
                let! doc = Lock.load "locks/app.json"
                do! Lock.compile (Lock.entry "app" doc) } ]
        x.Run "update" [] [ "update" ] rs
        write "src/B.cs" (cs "B")
        x.Run "verify" [] [ "verify" ] rs
        Assert.That(diff, Is.Empty)
        x.Run "replay" [] [ "replay" ] rs
        Assert.That(typeNames "out/app.dll", Is.EqualTo [ "A"; "B" ])

    /// `Sources` are what is compiled, so they are what the lock must say: a script that changes them
    /// after `resolve` gets them recorded, by file, and a lock with the mask does not pass them.
    [<Test; Category("Integration")>]
    member x.``sources changed after resolve are recorded as they are, C# and F#``() =
        write "src/A.cs" (cs "A")
        write "extra/X.cs" (cs "X")
        write "fs/a.fs" "module A\nlet x = 1\n"
        write "fs2/x.fs" "module X\nlet x = 1\n"
        let slashed (s: string) = s.Replace ('\\', '/')
        let app = csc { targetfwk "netstandard2.0"; target Library; grefs [ "netstandard.dll" ]; src (!! "src/*.cs"); out (File.make (root </> "out/app.dll")); resolve }
        let lib = fsc { targetfwk "netstandard2.0"; target Library; src (!! "fs/*.fs"); out (File.make (root </> "out/lib.dll")); resolve }
        let build label edited =
            Directory.CreateDirectory (root </> "out") |> ignore
            for f in [ "out/app.dll"; "out/lib.dll" ] do File.Delete (root </> f)
            x.Run label [] [ label ] [ label => recipe {
                let! c = app
                let! f = lib
                do! Lock.build "locks/app.json" (Lock.Compilation.Csc (if edited then { c with Sources = c.Sources @ [ slashed root + "/extra/X.cs" ] } else c))
                do! Lock.build "locks/lib.json" (Lock.Compilation.Fsc (if edited then { f with Fsc.Sources = f.Sources @ [ slashed root + "/fs2/x.fs" ] } else f)) } ]
        let lock name = File.ReadAllText (root </> "locks" </> name + ".json")
        build "edited" true
        Assert.That(typeNames "out/app.dll", Is.EqualTo [ "A"; "X" ])
        for line in [ "src/A.cs"; "extra/X.cs" ] do Assert.That(lock "app", Does.Contain ("\"$(ProjectRoot)/" + line + "\""))
        for line in [ "fs/a.fs"; "fs2/x.fs" ] do Assert.That(lock "lib", Does.Contain ("\"$(ProjectRoot)/" + line + "\""))
        Directory.Delete (root </> "locks", true)
        build "plain" false
        Assert.That(lock "app", Does.Contain "\"$(ProjectRoot)/src/*.cs\"")
        let e = Assert.Throws<XakeException>(fun () -> build "drift" true)
        Assert.That(e.Data0, Does.Contain "+ $(ProjectRoot)/extra/X.cs")

    /// What the library itself does to a resolved compilation: a generated file beside the masks
    /// keeps them; other paths are other files.
    [<Test>]
    member x.``a generated file keeps the masks, moved sources do not``() =
        write "src/A.cs" (cs "A")
        let c = x.Resolve (!! "src/*.cs")
        let slashed (s: string) = s.Replace ('\\', '/')
        let roots = Roots.builtin root
        let lines (c: Csc) =
            (Lock.parse roots (Lock.format roots { Configuration = ""; Properties = []; Entries = [ Lock.ofCsc c ] })).Entries.Head.Compilation.Sources
            |> List.map (fun s -> s.Substring ((slashed root).Length + 1)) |> String.concat "; "
        let generated = slashed root + "/obj/G.cs"
        Assert.That(lines { c with Sources = generated :: c.Sources; Generated = [ generated, "" ] }, Is.EqualTo "obj/G.cs; src/*.cs")
        Assert.That(lines (Csc.mapPaths (fun p -> p.Replace ("/src/A.cs", "/moved/A.cs")) c), Is.EqualTo "moved/A.cs")
        Assert.That(lines (Csc.mapPaths id c), Is.EqualTo "src/*.cs")

    /// A file whose name looks like a mask, in a list: a file, however the lock is built.
    [<Test; Category("Integration")>]
    member x.``a listed file with brackets in its name``() =
        write "src/A.cs" (cs "A")
        write "src/B[1].cs" (cs "B")
        let rs =
            [ "out/block/P.dll" ..> csc { targetfwk "netstandard2.0"; target Library; grefs [ "netstandard.dll" ]; src (!! "src/A.cs" ++ @"src/B\[1\].cs"); lock "locks/P.json" }
              "out/locks/P.dll" ..> Locks.compileAs "locks/P.json" "netstandard2.0" [] ]
        x.Run "block" [] [ "out/block/P.dll" ] rs
        x.Run "locks" [] [ "out/locks/P.dll" ] rs
        for path in [ "out/block/P.dll"; "out/locks/P.dll" ] do Assert.That(typeNames path, Is.EqualTo [ "A"; "B" ], path)
        // gone, it is a missing file, not a mask that names nothing
        File.Delete (root </> "src/B[1].cs")
        let e = Assert.Throws<XakeException>(fun () -> x.Run "missing" [] [ "out/block/P.dll" ] rs)
        Assert.That(e.Data0, Does.Contain "B[1].cs")

    /// Without a lock too: `csc` and `fsc` depend on the masks of `src` and `resources`.
    [<Test; Category("Integration")>]
    member x.``a file added under a source or a resource mask reruns the compile``() =
        write "src/A.cs" (cs "A")
        write "res/a.txt" "a"
        write "fs/a.fs" "module A\nlet x = 1\n"
        let runs = ResizeArray<string> ()
        let build label =
            runs.Clear ()
            x.Run label [] [ "out/app.dll"; "out/lib.dll" ]
                [ "out/app.dll" ..> recipe {
                    runs.Add "app"
                    do! csc { targetfwk "netstandard2.0"; target Library; grefs [ "netstandard.dll" ]; src (!! "src/*.cs"); resources (resourceset { includes "res/*.txt" }) } }
                  "out/lib.dll" ..> recipe {
                    runs.Add "lib"
                    do! fsc { targetfwk "netstandard2.0"; target Library; src (!! "fs/*.fs") } } ]
            List.ofSeq runs |> List.sort
        Assert.That(build "first", Is.EqualTo [ "app"; "lib" ])
        Assert.That(build "same", Is.Empty)
        write "src/B.cs" (cs "B")
        Assert.That(build "source", Is.EqualTo [ "app" ])
        Assert.That(typeNames "out/app.dll", Is.EqualTo [ "A"; "B" ])
        write "res/b.txt" "b"
        Assert.That(build "resource", Is.EqualTo [ "app" ])
        write "fs/b.fs" "module B\nlet y = 1\n"
        Assert.That(build "fsharp", Is.EqualTo [ "lib" ])
        Assert.That(build "same again", Is.Empty)

    /// The build that writes the lock depends on it, like every later one.
    [<Test; Category("Integration")>]
    member x.``a lock edited or deleted after the build that recorded it reruns the compile``() =
        write "src/A.cs" (cs "A")
        let mutable runs = 0
        let build label =
            runs <- 0
            x.Run label [] [ "out/app.dll" ] [ "out/app.dll" ..> recipe {
                runs <- runs + 1
                do! ``Lock masks``.Lib (!! "src/*.cs") } ]
            runs
        Assert.That(build "record", Is.EqualTo 1)
        Assert.That(build "same", Is.EqualTo 0)
        File.AppendAllText (root </> "locks/app.json", "\n")
        Assert.That(build "edited", Is.EqualTo 1)
        File.Delete (root </> "locks/app.json")
        Assert.That(build "deleted", Is.EqualTo 1)
        Assert.That(File.Exists (root </> "locks/app.json"))
        Assert.That(build "same again", Is.EqualTo 0)
