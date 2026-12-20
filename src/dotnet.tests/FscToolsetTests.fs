namespace Tests

open System.IO
open NUnit.Framework

open Xake
open Xake.Tasks
open Xake.Dotnet

/// The F# compiler from a package: `fsc { toolset }` and the script variable `FSC_TOOLSET` name a
/// package shaped as the SDK's `FSharp/` folder under `tools/fsharp/` (`Xake.FSharp.Compiler`).
/// The package here is made by copying the SDK's own folder into the build's package folder
/// under a test id, so nothing is fetched: `DotNetFwk.restorePackage` finds it in place.
[<TestFixture>]
type ``Fsc toolset compiler``() =
    inherit XakeTestBase("fsctoolset")

    let packageId = "Test.FSharp.Compiler"
    let version = "1.0.0-test"
    let spec = packageId + "/" + version
    let norm (p: string) = p.Replace('\\', '/')

    /// Resolves `build` in a rule with `vars`: the `Fsc`, or the failure text.
    member x.Resolve (name: string) (vars: (string * string) list) (build: unit -> Recipe<ExecContext, Fsc>) =
        let resolved = ref None
        try
            do xake {x.TestOptions with FileLog = name + ".log"; ThrowOnError = true; ScriptVars = vars} {
                want ([name])
                rules [ name => recipe { let! f = build () in resolved.Value <- Some f } ]
            }
            Choice1Of2 (Option.get resolved.Value)
        with e -> Choice2Of2 (e.ToString())

    /// The package folder of the test package, made once from the SDK's `FSharp/` folder.
    member x.SeedPackage () =
        let dir = x.PackageRoot </> packageId.ToLowerInvariant() </> version
        let fsharp = dir </> "tools" </> "fsharp"
        if not (File.Exists (fsharp </> "fsc.dll")) then
            File.WriteAllText ("seed.fs", "module Seed\n")
            let sdkFsc =
                match x.Resolve "seed" [] (fun () -> fsc { targetfwk "netstandard2.0"; src !!"seed.fs"; out (File.make "seed.dll"); resolve }) with
                | Choice1Of2 f -> f.Dependencies.Compiler.Path
                | Choice2Of2 text -> failwith text
            let source = Path.GetDirectoryName sdkFsc
            for file in Directory.GetFiles (source, "*", SearchOption.AllDirectories) do
                let target = fsharp </> Path.GetRelativePath (source, file)
                Directory.CreateDirectory (Path.GetDirectoryName target) |> ignore
                File.Copy (file, target, true)
        norm (Path.GetFullPath fsharp)

    [<Test>]
    member __.``parseToolset takes a version or an id and a version``() =
        Assert.That(Fsc.parseToolset "10.0.404", Is.EqualTo ((Fsc.toolsetPackageId, "10.0.404")))
        Assert.That(Fsc.parseToolset " My.Fsc / 1.2.3 ", Is.EqualTo (("My.Fsc", "1.2.3")))
        Assert.Throws<exn>(fun () -> Fsc.parseToolset "a/b/c" |> ignore) |> ignore
        Assert.Throws<exn>(fun () -> Fsc.parseToolset "/1.0" |> ignore) |> ignore

    [<Test; Category("Integration")>]
    member x.``the block's toolset names the compiler and the .NET default FSharp.Core``() =
        let fsharp = x.SeedPackage ()
        File.WriteAllText ("a.fs", "module A\nlet a = 1\n")
        match x.Resolve "block" [] (fun () -> fsc { src !!"a.fs"; out (File.make "block.dll"); toolset spec; resolve }) with
        | Choice2Of2 text -> Assert.Fail text
        | Choice1Of2 f ->
            Assert.That(norm f.Dependencies.Compiler.Path, Is.EqualTo (fsharp + "/fsc.dll"))
            let fsharpCore = f.Dependencies.References |> List.map (fun r -> norm r.Path) |> List.filter (fun p -> p.EndsWith "/FSharp.Core.dll")
            Assert.That(fsharpCore, Is.EqualTo [ fsharp + "/FSharp.Core.dll" ], "the compiler's own FSharp.Core, not the SDK's")

    [<Test; Category("Integration")>]
    member x.``the block's toolset wins over FSC_TOOLSET``() =
        let fsharp = x.SeedPackage ()
        File.WriteAllText ("a.fs", "module A\nlet a = 1\n")
        let vars = [ "FSC_TOOLSET", "No.Such.Compiler/9.9.9" ]
        match x.Resolve "wins" vars (fun () -> fsc { targetfwk "netstandard2.0"; src !!"a.fs"; out (File.make "wins.dll"); toolset spec; resolve }) with
        | Choice2Of2 text -> Assert.Fail text
        | Choice1Of2 f -> Assert.That(norm f.Dependencies.Compiler.Path, Is.EqualTo (fsharp + "/fsc.dll"))

    [<Test; Category("Integration")>]
    member x.``FSC_TOOLSET compiles with the package's fsc``() =
        let fsharp = x.SeedPackage ()
        try File.Delete "var/hello.dll" with _ -> ()
        do xake {x.TestOptions with FileLog = "fsctoolset-var.log"; FileLogLevel = Verbosity.Diag; ThrowOnError = true
                                    ScriptVars = [ "FSC_TOOLSET", spec ]} {
            want (["var/hello.dll"])
            rules [
                "var/hello.dll" ..> recipe {
                    do! need ["var.fs"]
                    do! fsc { targetfwk "netstandard2.0"; src !!"var.fs" }
                }
                "var.fs" ..> writeText "module Hello\nlet hello = \"hi\"\n"
            ]
        }
        Assert.That(File.Exists "var/hello.dll", Is.True, "fsc did not produce var/hello.dll")
        let log = norm (File.ReadAllText "fsctoolset-var.log")
        Assert.That(log, Does.Contain (fsharp + "/fsc.dll"), "the compiler that ran is the package's")

    [<Test; Category("Integration")>]
    member x.``a toolset package without tools/fsharp/fsc.dll fails naming it``() =
        let dir = x.PackageRoot </> "empty.fsharp.compiler" </> "1.0.0"
        Directory.CreateDirectory dir |> ignore
        File.WriteAllText ("a.fs", "module A\nlet a = 1\n")
        match x.Resolve "empty" [] (fun () -> fsc { targetfwk "netstandard2.0"; src !!"a.fs"; out (File.make "empty.dll"); toolset "Empty.FSharp.Compiler/1.0.0"; resolve }) with
        | Choice1Of2 _ -> Assert.Fail "expected the resolve to fail"
        | Choice2Of2 text -> Assert.That(text, Does.Contain "fsc toolset Empty.FSharp.Compiler 1.0.0: the package folder")

    // HERMETIC=on: a compiler package under the build's package folder needs no SDK pin
    [<Test; Category("Integration")>]
    member x.``HERMETIC=on accepts the toolset compiler without an SDK pin``() =
        let fsharp = x.SeedPackage ()
        File.WriteAllText ("a.fs", "module A\nlet a = 1\n")
        let vars = [ "HERMETIC", "on"; "NUGET_PACKAGES", x.PackageRoot; "FSC_TOOLSET", spec ]
        match x.Resolve "hermetic" vars (fun () -> fsc { targetfwk "netstandard2.0"; src !!"a.fs"; out (File.make "hermetic.dll"); resolve }) with
        | Choice2Of2 text -> Assert.Fail text
        | Choice1Of2 f -> Assert.That(norm f.Dependencies.Compiler.Path, Is.EqualTo (fsharp + "/fsc.dll"))
