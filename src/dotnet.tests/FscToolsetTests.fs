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

    // The published package from nuget.org, end to end: the lock-independent part of what a user
    // gets. Linux and macOS run its tools/fsharp/ (linux-x64), Windows its own tools/fsharp-<rid>/.
    [<Test; Category("Integration")>]
    member x.``the published Xake_FSharp_Compiler compiles on this platform``() =
        try File.Delete "published/hello.dll" with _ -> ()
        do xake {x.TestOptions with FileLog = "fsctoolset-published.log"; FileLogLevel = Verbosity.Diag; ThrowOnError = true
                                    ScriptVars = [ "FSC_TOOLSET", "10.0.403" ]} {
            want (["published/hello.dll"])
            rules [
                "published/hello.dll" ..> recipe {
                    do! need ["published.fs"]
                    do! fsc { targetfwk "netstandard2.0"; src !!"published.fs" }
                }
                "published.fs" ..> writeText "module Hello\nlet hello = sprintf \"%A\" [ 1; 2 ]\n"
            ]
        }
        Assert.That(File.Exists "published/hello.dll", Is.True, "fsc did not produce published/hello.dll")
        let log = norm (File.ReadAllText "fsctoolset-published.log")
        let rid = CompilerRunner.Variant.rid (CompilerRunner.ReadyToRun.host ())
        if rid.StartsWith "win-" then
            Assert.That(log, Does.Contain (sprintf "running tools/fsharp-%s/fsc.dll" rid), "Windows runs its own compiler")
        else
            Assert.That(log, Does.Contain "/xake.fsharp.compiler/10.0.403", "the compiler is the package's")
            Assert.That(log, Does.Not.Contain "this platform's variant")
            if rid <> "linux-x64" then Assert.That(log, Does.Contain "running it with DOTNET_ReadyToRun=0")

    [<Test>]
    member __.``parseToolset takes a version or an id and a version``() =
        Assert.That(Fsc.parseToolset "10.0.404", Is.EqualTo ((Fsc.toolsetPackageId, Fsc.LatestRevision "10.0.404")))
        Assert.That(Fsc.parseToolset " My.Fsc / 1.2.3 ", Is.EqualTo (("My.Fsc", Fsc.LatestRevision "1.2.3")))
        Assert.Throws<exn>(fun () -> Fsc.parseToolset "a/b/c" |> ignore) |> ignore
        Assert.Throws<exn>(fun () -> Fsc.parseToolset "/1.0" |> ignore) |> ignore

    // three parts float to the newest revision; four parts or a prerelease are exact, in the
    // form NuGet names the package folder
    [<Test>]
    member __.``parseToolset floats a bare version and normalizes an exact one``() =
        Assert.That(snd (Fsc.parseToolset "10.0.405"), Is.EqualTo (Fsc.LatestRevision "10.0.405"))
        Assert.That(snd (Fsc.parseToolset "10.0.0405"), Is.EqualTo (Fsc.LatestRevision "10.0.405"))
        Assert.That(snd (Fsc.parseToolset "10.0.405.1"), Is.EqualTo (Fsc.Exact "10.0.405.1"))
        Assert.That(snd (Fsc.parseToolset "10.0.405.0"), Is.EqualTo (Fsc.Exact "10.0.405"))
        Assert.That(snd (Fsc.parseToolset "1.0.0-Test"), Is.EqualTo (Fsc.Exact "1.0.0-test"))

    [<Test>]
    member __.``revisionOf matches the base version and its revisions only``() =
        Assert.That(DotNetFwk.revisionOf "10.0.405" "10.0.405", Is.EqualTo (Some (bigint 0)))
        Assert.That(DotNetFwk.revisionOf "10.0.405" "10.0.405.12", Is.EqualTo (Some (bigint 12)))
        for other in [ "10.0.406"; "10.0.4050"; "10.0.405-preview"; "10.0.405.1.2"; "10.0" ] do
            Assert.That(DotNetFwk.revisionOf "10.0.405" other, Is.EqualTo None, other)
        Assert.That(DotNetFwk.assetsVersionOf "Rev.Fsc" "{ \"libraries\": { \"rev.fsc/10.0.405.1\": {} } }", Is.EqualTo (Some "10.0.405.1"))

    [<Test; Category("Integration")>]
    member x.``the block's toolset names the compiler; the .NET default FSharp.Core is the package's``() =
        let fsharp = x.SeedPackage ()
        File.WriteAllText ("a.fs", "module A\nlet a = 1\n")
        match x.Resolve "block" [] (fun () -> fsc { src !!"a.fs"; out (File.make "block.dll"); toolset spec; resolve }) with
        | Choice2Of2 text -> Assert.Fail text
        | Choice1Of2 f ->
            Assert.That(norm f.Dependencies.Compiler.Path, Is.EqualTo (fsharp + "/fsc.dll"))
            let fsharpCore = f.Dependencies.References |> List.map (fun r -> norm r.Path) |> List.filter (fun p -> p.EndsWith "/FSharp.Core.dll")
            // not tools/fsharp/FSharp.Core.dll: fsc copies it into the output, and in a published
            // package it is ReadyToRun for linux-x64
            let nuget = norm(x.PackageRoot).TrimEnd '/'
            Assert.That(fsharpCore, Is.EqualTo [ sprintf "%s/fsharp.core/%s/lib/netstandard2.1/FSharp.Core.dll" nuget DotNetFwk.fsharpCoreVersion ],
                        "the FSharp.Core package, not the compiler's or the SDK's")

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
        match x.Resolve "empty" [] (fun () -> fsc { targetfwk "netstandard2.0"; src !!"a.fs"; out (File.make "empty.dll"); toolset "Empty.FSharp.Compiler/1.0.0.0"; resolve }) with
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

/// Revisions of a compiler package: a bare `<major>.<minor>.<patch>` takes the newest one NuGet
/// finds, a four-part version exactly that one. The packages live in a local feed of the test's
/// own project root, whose `nuget.config` maps the test id to that feed only.
[<TestFixture>]
type ``Fsc toolset revisions``() =
    inherit XakeTestBase("fsctoolsetrev")

    let packageId = "Xake.Test.FSharp.Compiler.Rev"
    let norm (p: string) = p.Replace('\\', '/')

    /// A project root with a feed holding `versions` of the test package (each with the SDK's
    /// `fsc.dll` under `tools/fsharp/`) and a `nuget.config` that maps the test id to it.
    member x.RootWithFeed (name: string) (sdkFsc: string) (versions: string list) =
        let root = Path.GetFullPath name
        if Directory.Exists root then Directory.Delete (root, true)
        let feed = root </> "feed"
        Directory.CreateDirectory feed |> ignore
        for v in versions do
            use zip = System.IO.Compression.ZipFile.Open (feed </> sprintf "%s.%s.nupkg" packageId v, System.IO.Compression.ZipArchiveMode.Create)
            let nuspec = zip.CreateEntry (packageId + ".nuspec")
            do
                use w = new StreamWriter (nuspec.Open ())
                w.Write (sprintf """<?xml version="1.0"?><package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd"><metadata><id>%s</id><version>%s</version><authors>test</authors><description>test</description></metadata></package>""" packageId v)
            let dll = zip.CreateEntry "tools/fsharp/fsc.dll"
            do
                use out = dll.Open ()
                out.Write (File.ReadAllBytes sdkFsc)
        File.WriteAllText (root </> "nuget.config", sprintf """<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <add key="local" value="%s" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local"><package pattern="%s" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
""" feed packageId)
        File.WriteAllText (root </> "a.fs", "module A\nlet a = 1\n")
        root

    /// The SDK's `fsc.dll`, from a resolve without a toolset.
    member x.SdkFsc () =
        File.WriteAllText ("seed.fs", "module Seed\n")
        match x.Run x.TestOptions.ProjectRoot "seed" [] (fun () -> fsc { targetfwk "netstandard2.0"; src !!"seed.fs"; out (File.make "seed.dll"); resolve }) with
        | Choice1Of2 (f: Fsc) -> f.Dependencies.Compiler.Path
        | Choice2Of2 text -> failwith text

    /// Runs `build` in a rule under `root` with `vars`: the value, or the failure text.
    member x.Run<'T> (root: string) (name: string) (vars: (string * string) list) (build: unit -> Recipe<ExecContext, 'T>) : Choice<'T, string> =
        let resolved = ref None
        try
            do xake {x.TestOptions with ProjectRoot = root; FileLog = root </> (name + ".log"); ThrowOnError = true; ScriptVars = vars} {
                want ([name])
                rules [ name => recipe { let! v = build () in resolved.Value <- Some v } ]
            }
            Choice1Of2 (Option.get resolved.Value)
        with e -> Choice2Of2 (e.ToString())

    member x.Compiler (root: string) (name: string) (spec: string) =
        // the reference packages come from the fixture's shared folder, the compiler package from the feed
        let vars = [ "NUGET_PACKAGES", root </> ".packages" ]
        match x.Run root name vars (fun () -> fsc { targetfwk "netstandard2.0"; src !!"a.fs"; out (File.make (root </> name + ".dll")); toolset spec; resolve }) with
        | Choice1Of2 (f: Fsc) -> norm f.Dependencies.Compiler.Path
        | Choice2Of2 text -> Assert.Fail text; ""

    [<Test; Category("Integration")>]
    member x.``a bare version takes the newest revision``() =
        let root = x.RootWithFeed "newest" (x.SdkFsc ()) [ "10.0.405"; "10.0.405.1"; "10.0.406" ]
        let path = x.Compiler root "newest" (packageId + "/10.0.405")
        Assert.That(path, Does.EndWith ("/" + packageId.ToLowerInvariant() + "/10.0.405.1/tools/fsharp/fsc.dll"))

    [<Test; Category("Integration")>]
    member x.``a bare version with no revision published takes the base``() =
        let root = x.RootWithFeed "base" (x.SdkFsc ()) [ "10.0.405" ]
        let path = x.Compiler root "base" (packageId + "/10.0.405")
        Assert.That(path, Does.EndWith ("/" + packageId.ToLowerInvariant() + "/10.0.405/tools/fsharp/fsc.dll"))

    [<Test; Category("Integration")>]
    member x.``an explicit .0 is the base exactly, though a revision exists``() =
        let root = x.RootWithFeed "exact" (x.SdkFsc ()) [ "10.0.405"; "10.0.405.1" ]
        let path = x.Compiler root "exact" (packageId + "/10.0.405.0")
        Assert.That(path, Does.EndWith ("/" + packageId.ToLowerInvariant() + "/10.0.405/tools/fsharp/fsc.dll"))

    // NUGET_FETCH=off: no restore, the highest revision the package folder already has
    [<Test; Category("Integration")>]
    member x.``with fetching off the newest revision in the package folder wins``() =
        let root = Path.GetFullPath "fetchoff"
        if Directory.Exists root then Directory.Delete (root, true)
        let pkgs = root </> "pkgs"
        for v in [ "10.0.405"; "10.0.405.2"; "10.0.405.10"; "10.0.406" ] do
            Directory.CreateDirectory (pkgs </> packageId.ToLowerInvariant() </> v) |> ignore
        match x.Run root "fetchoff" [ "NUGET_FETCH", "off" ] (fun () -> DotNetFwk.restoreLatestRevision (Some pkgs) packageId "10.0.405") with
        | Choice2Of2 text -> Assert.Fail text
        | Choice1Of2 (version, dir) ->
            Assert.That(version, Is.EqualTo "10.0.405.10")
            Assert.That(norm dir, Does.EndWith "/10.0.405.10")
        match x.Run root "fetchoffnone" [ "NUGET_FETCH", "off" ] (fun () -> DotNetFwk.restoreLatestRevision (Some pkgs) packageId "9.0.100") with
        | Choice1Of2 _ -> Assert.Fail "expected a failure with nothing in the folder"
        | Choice2Of2 text -> Assert.That(text, Does.Contain("NUGET_FETCH=off").And.Contain "9.0.100 (any revision)")

/// A compiler package cut from one platform's SDK holds ReadyToRun images for that platform; the
/// runner runs such a compiler elsewhere with `DOTNET_ReadyToRun=0` (another platform's runtime
/// refuses to load them). No foreign package here (no offline fixture): the decode is tested on
/// PE machine values, the check on the SDK's own compiler, which matches the host.
[<TestFixture>]
type ``Compiler ReadyToRun platform``() =

    let platform os arch : CompilerRunner.ReadyToRun.Platform = { Os = os; Arch = arch }

    [<Test>]
    member _.``decode reads the platform from a ReadyToRun PE machine``() =
        let decode = CompilerRunner.ReadyToRun.decode
        Assert.That(decode 0xFD1D, Is.EqualTo (Some (platform "linux" "x64")))
        Assert.That(decode 0xEC20, Is.EqualTo (Some (platform "osx" "arm64")))
        Assert.That(decode 0x8664, Is.EqualTo (Some (platform "windows" "x64")))
        Assert.That(decode 0xAA64, Is.EqualTo (Some (platform "windows" "arm64")))
        Assert.That(decode (0xAA64 ^^^ 0x7B79), Is.EqualTo (Some (platform "linux" "arm64")))
        Assert.That(decode (0x8664 ^^^ 0x4644), Is.EqualTo (Some (platform "osx" "x64")))
        Assert.That(decode 0x1234, Is.EqualTo None)

    [<Test>]
    member _.``the SDK's own fsc.dll is not foreign, an IL-only assembly has no platform``() =
        let sdkFsc =
            DotNetFwk.dotnetRoot () |> Option.get
            |> fun root -> Directory.GetDirectories (root </> "sdk") |> Array.map (fun d -> d </> "FSharp" </> "fsc.dll") |> Array.find File.Exists
        let host = CompilerRunner.ReadyToRun.host ()
        Assert.That(CompilerRunner.ReadyToRun.foreignTo host sdkFsc, Is.EqualTo None, sdkFsc)
        // the test assembly itself is IL-only
        let self = System.Reflection.Assembly.GetExecutingAssembly().Location
        Assert.That(CompilerRunner.ReadyToRun.platformOf self, Is.EqualTo None)

    [<Test>]
    member _.``a foreign ReadyToRun compiler gets DOTNET_ReadyToRun=0 unless it is set``() =
        let sdkFsc =
            DotNetFwk.dotnetRoot () |> Option.get
            |> fun root -> Directory.GetDirectories (root </> "sdk") |> Array.map (fun d -> d </> "FSharp" </> "fsc.dll") |> Array.find File.Exists
        match CompilerRunner.ReadyToRun.platformOf sdkFsc with
        | None -> Assert.Ignore "the SDK's fsc.dll is not ReadyToRun here"
        | Some own ->
            let elsewhere = if own.Os = "linux" then platform "osx" own.Arch else platform "linux" own.Arch
            Assert.That(CompilerRunner.ReadyToRun.foreignTo elsewhere sdkFsc, Is.EqualTo (Some own))
            // on the host: nothing added
            let env, note = CompilerRunner.ReadyToRun.environmentFor (CompilerRunner.Dotnet sdkFsc) []
            Assert.That(env, Is.Empty)
            Assert.That(note, Is.EqualTo None)
            // native launchers are never touched
            let env, _ = CompilerRunner.ReadyToRun.environmentFor (CompilerRunner.Native sdkFsc) []
            Assert.That(env, Is.Empty)

/// A package with a compiler of another platform in `tools/fsharp-<rid>/` (Windows on arm64):
/// which compiler the runner picks for a host, and the variant checked against the package's
/// `provenance.json`. The files are stand-ins: nothing here is run.
[<TestFixture>]
type ``Compiler package variant``() =

    let sha (text: string) =
        use algo = System.Security.Cryptography.SHA256.Create ()
        algo.ComputeHash (System.Text.Encoding.UTF8.GetBytes text) |> Array.map (sprintf "%02x") |> String.concat ""

    /// A fresh package folder: tools/fsharp/fsc.dll, tools/fsharp-win-arm64/{fsc.dll, cs/r.dll},
    /// and a provenance.json listing the variant (unless `listed` is false).
    let package (name: string) (listed: bool) =
        let pkg = Path.GetFullPath (Path.Combine ("variant-tests", name, "xake.fsharp.compiler", "1.0.0"))
        if Directory.Exists pkg then Directory.Delete (pkg, true)
        let write (rel: string) (text: string) =
            let path = Path.Combine (pkg, rel)
            Directory.CreateDirectory (Path.GetDirectoryName path) |> ignore
            File.WriteAllText (path, text)
        write "tools/fsharp/fsc.dll" "main"
        write "tools/fsharp-win-arm64/fsc.dll" "arm64 fsc"
        write "tools/fsharp-win-arm64/cs/r.dll" "arm64 resources"
        let variants =
            if listed then
                sprintf """{ "win-arm64": { "folder": "tools/fsharp-win-arm64", "files": { "cs/r.dll": "%s", "fsc.dll": "%s" } } }"""
                    (sha "arm64 resources") (sha "arm64 fsc")
            else "{}"
        write "provenance.json" (sprintf """{ "files": { "fsc.dll": "%s" }, "variants": %s }""" (sha "main") variants)
        pkg

    let mainFsc (pkg: string) = Path.Combine (pkg, "tools", "fsharp", "fsc.dll")
    let variantDir (pkg: string) = Path.Combine (pkg, "tools", "fsharp-win-arm64")
    let error = function Result.Error (msg: string) -> msg | Ok () -> Assert.Fail "expected the variant to fail verification"; ""

    [<Test>]
    member _.``the RID of a platform names the folder``() =
        Assert.That(CompilerRunner.Variant.rid { Os = "windows"; Arch = "arm64" }, Is.EqualTo "win-arm64")
        Assert.That(CompilerRunner.Variant.rid { Os = "osx"; Arch = "arm64" }, Is.EqualTo "osx-arm64")

    [<Test>]
    member _.``a host with a variant folder gets it, the others the main compiler``() =
        let pkg = package "choose" true
        Assert.That(CompilerRunner.Variant.choose (mainFsc pkg) "win-arm64", Is.EqualTo (Some (pkg, variantDir pkg)))
        Assert.That(CompilerRunner.Variant.choose (mainFsc pkg) "win-x64", Is.EqualTo None)
        Assert.That(CompilerRunner.Variant.choose (mainFsc pkg) "osx-arm64", Is.EqualTo None)
        // only a package's tools/fsharp/fsc.dll has variants: not the variant itself, not an SDK's
        Assert.That(CompilerRunner.Variant.choose (Path.Combine (variantDir pkg, "fsc.dll")) "win-arm64", Is.EqualTo None)
        Assert.That(CompilerRunner.Variant.choose "/usr/share/dotnet/sdk/10.0.405/FSharp/fsc.dll" "win-arm64", Is.EqualTo None)

    [<Test>]
    member _.``a variant that matches provenance.json verifies``() =
        let pkg = package "verify-ok" true
        Assert.That(CompilerRunner.Variant.verify pkg "win-arm64" (variantDir pkg), Is.EqualTo (Ok () : Result<unit, string>))

    [<Test>]
    member _.``a changed, an extra or an unlisted variant file fails naming it``() =
        let pkg = package "verify-tampered" true
        File.AppendAllText (Path.Combine (variantDir pkg, "fsc.dll"), "x")
        let msg = error (CompilerRunner.Variant.verify pkg "win-arm64" (variantDir pkg))
        Assert.That(msg, Does.Contain "fsc.dll")
        Assert.That(msg, Does.Contain "does not match")

        let pkg = package "verify-extra" true
        File.WriteAllText (Path.Combine (variantDir pkg, "extra.dll"), "?")
        let msg = error (CompilerRunner.Variant.verify pkg "win-arm64" (variantDir pkg))
        Assert.That(msg, Does.Contain "extra.dll")
        Assert.That(msg, Does.Contain "not listed")

        let pkg = package "verify-missing" true
        File.Delete (Path.Combine (variantDir pkg, "cs", "r.dll"))
        let msg = error (CompilerRunner.Variant.verify pkg "win-arm64" (variantDir pkg))
        Assert.That(msg, Does.Contain "r.dll")
        Assert.That(msg, Does.Contain "missing")

    [<Test>]
    member _.``a variant folder provenance.json does not list, or no provenance.json, fails``() =
        let pkg = package "verify-unlisted" false
        Assert.That(error (CompilerRunner.Variant.verify pkg "win-arm64" (variantDir pkg)), Does.Contain "does not list")
        File.Delete (Path.Combine (pkg, "provenance.json"))
        Assert.That(error (CompilerRunner.Variant.verify pkg "win-arm64" (variantDir pkg)), Does.Contain "no provenance.json")
