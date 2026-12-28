namespace Tests

open System.IO
open NUnit.Framework

open Xake
open Xake.Dotnet
open Xake.Hermetic.Dotnet

/// `Solution`: the projects and the layout said once; locks, builds, run folders and rules made of it.
[<TestFixture>]
type ``Solution of locked projects``() =
    inherit XakeTestBase("solution")

    let mutable root = ""

    let write (file: string) (text: string) =
        Directory.CreateDirectory (Path.GetDirectoryName (root </> file)) |> ignore
        File.WriteAllText (root </> file, text)
    let edit (file: string) (from: string) (into: string) =
        let text = File.ReadAllText (root </> file)
        Assert.That(text, Does.Contain from)
        File.WriteAllText (root </> file, text.Replace (from, into))
    let has (file: string) = File.Exists (root </> file)

    let projects = [ "src/*/*.csproj"; "src/*/*.fsproj" ]
    let ofProjects = { Solution.Default with Projects = projects }
    let ofDescriptions = { Solution.Default with Projects = [ "src/*/xake.project.json" ] }

    let csproj (properties: string) (items: string) =
        sprintf "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup>%s</PropertyGroup><ItemGroup>%s</ItemGroup></Project>" properties items
    let description name language sources (refs: string list) version =
        sprintf """{ "name": "%s", "project": "%s.proj", "language": "%s", "kind": "library", "frameworks": ["netstandard2.0"], "sources": ["%s"], "projectRefs": [%s]%s }"""
            name name language sources (refs |> List.map (sprintf "\"%s\"") |> String.concat ", ")
            (if version = "" then "" else sprintf """, "packages": [{ "id": "FSharp.Core", "version": "%s" }]""" version)

    [<SetUp>]
    member _.Folder() =
        root <- Path.GetFullPath TestContext.CurrentContext.Test.ID
        if Directory.Exists root then Directory.Delete (root, true)
        Directory.CreateDirectory root |> ignore

    member private x.Run (label: string) (s: Solution list) (body: Recipe<ExecContext, unit>) =
        xake {x.TestOptions with ProjectRoot = root; DbFileName = root </> ".xake"; FileLog = root </> (label + ".log"); ThrowOnError = true; ScriptVars = [ "CI", "off" ]; FileLogLevel = Loud} {
            want [ label ]
            rules ((label => body) :: List.collect Solution.rules s)
        }

    member private x.Fails (label: string) (s: Solution) (body: Recipe<ExecContext, unit>) : string =
        (Assert.Catch(fun () -> x.Run label [ s ] body)).ToString ()

    [<TestCase("locks/$(project).json", "", "Solution.Lock = \"locks/$(project).json\": $(configuration) is missing; without it two builds would write the same file")>]
    [<TestCase("locks/$(project)/$(configuration)/$(framework).json", "", "a lock holds every framework of its project, so $(framework) cannot be in its path")>]
    [<TestCase("", "out/$(configuration)/$(project)", "Solution.Output = \"out/$(configuration)/$(project)\": $(framework) is missing")>]
    [<TestCase("", "out/$(cfg)/$(framework)/$(project)", "Solution.Output = \"out/$(cfg)/$(framework)/$(project)\": unknown name $(cfg); a path knows $(project), $(configuration) and $(framework)")>]
    [<TestCase("", "out/(configuration:*)/$(framework)", "write $(configuration) instead of the group (configuration:..)")>]
    [<TestCase("", "out/(brand:{a,b})/$(configuration)/$(framework)", "the group (brand:..) is for Solution.patterns; here a value belongs in its place")>]
    member _.``a wrong path fails when the script starts``(locks: string, outputs: string, message: string) =
        let s =
            { Solution.Default with
                Lock = (if locks = "" then Solution.Default.Lock else locks)
                Output = (if outputs = "" then Solution.Default.Output else outputs) }
        let e = Assert.Catch(fun () -> Solution.rules s |> ignore)
        Assert.That(e.Message, Does.Contain message)

    /// The whole way over project files: a library with docs and a satellite, an application of .NET that
    /// uses it, an application of .NET Framework, an F# library.
    [<Test; Category("Integration")>]
    member x.``project files: lock, build, deploy, stale``() =
        write "src/Core/Core.csproj" (csproj "<TargetFramework>netstandard2.0</TargetFramework><GenerateDocumentationFile>true</GenerateDocumentationFile><NoWarn>CS1591</NoWarn>" "")
        write "src/Core/Core.cs" "namespace Core { /// <summary>S</summary>\npublic static class G { public static string Hi => \"hi\"; } }\n"
        for culture, text in [ "", "hello"; ".de", "hallo" ] do
            write (sprintf "src/Core/Strings%s.resx" culture) (sprintf "<root><resheader name=\"resmimetype\"><value>text/microsoft-resx</value></resheader><resheader name=\"version\"><value>2.0</value></resheader><data name=\"k\"><value>%s</value></data></root>" text)
        write "src/App/App.csproj" (csproj "<TargetFramework>net8.0</TargetFramework><OutputType>Exe</OutputType>" "<ProjectReference Include=\"../Core/Core.csproj\" />")
        write "src/App/App.cs" "public static class P { public static int Main() => Core.G.Hi.Length; }\n"
        write "src/Tool/Tool.csproj" (csproj "<TargetFramework>net472</TargetFramework><OutputType>Exe</OutputType>" "")
        write "src/Tool/Tool.cs" "public static class T { public static void Main() { } }\n"
        write "src/FLib/FLib.fsproj" (csproj "<TargetFramework>netstandard2.0</TargetFramework>" "<Compile Include=\"Lib.fs\" /><PackageReference Update=\"FSharp.Core\" Version=\"8.0.100\" />")
        write "src/FLib/Lib.fs" "module FLib\nlet x = 1\n"
        let s = ofProjects
        let missing = x.Fails "missing" s (Solution.build s "Release")
        for name in [ "Core"; "App"; "Tool"; "FLib" ] do Assert.That(missing, Does.Contain (sprintf "'%s' ('locks/%s/Release.json')" name name))
        x.Run "lock" [ s ] (Solution.lock s "Release")
        Assert.That(Directory.GetFiles (root, Description.FileName, SearchOption.AllDirectories), Is.Empty, "the locks are all the import leaves")
        x.Run "check" [ s ] (Solution.check s "Release")
        Assert.That(Directory.Exists (root </> "out"), Is.False, "check builds nothing")
        x.Run "build" [ s ] (Solution.build s "Release")
        for f in [ "netstandard2.0/Core/Core.dll"; "netstandard2.0/Core/Core.xml"; "netstandard2.0/Core/de/Core.resources.dll"
                   "net8.0/App/App.dll"; "net472/Tool/Tool.exe"; "netstandard2.0/FLib/FLib.dll" ] do
            Assert.That(has ("out/Release/" + f), f)
        x.Run "deploy" [ s ] (Solution.publish s "Release")
        for f in [ "net8.0/App/App.dll"; "net8.0/App/Core.dll"; "net8.0/App/App.runtimeconfig.json"; "net472/Tool/Tool.exe" ] do
            Assert.That(has ("publish/Release/" + f), f)
        Assert.That(Directory.Exists (root </> "publish/Release/netstandard2.0"), Is.False, "a library has no publish folder")
        // the project file says something else now
        edit "src/Core/Core.csproj" "CS1591" "CS1591;CS0168"
        for label, body in [ "stale-build", Solution.build s "Release"; "stale-check", Solution.check s "Release" ] do
            Assert.That(x.Fails label s body, Does.Contain "/src/Core/Core.csproj' changed since the import that wrote it; run the import again")
        x.Run "lock-again" [ s ] (Solution.lock s "Release")
        x.Run "build-again" [ s ] (Solution.build s "Release")

    /// The newest installed SDK of a major version an import runs on (8.0.300+), pinned in the test's `global.json`;
    /// without one the test is skipped.
    member private _.PinSdk (major: int) =
        let sdks =
            DirectoryInfo(Option.get (DotNetFwk.dotnetRoot ()) </> "sdk").GetDirectories ()
            |> Array.choose (fun d -> match System.Version.TryParse d.Name with | true, v when v.Major = major && v >= System.Version (8, 0, 300) -> Some v | _ -> None)
        if Array.isEmpty sdks then Assert.Ignore (sprintf "no .NET SDK %d on this machine" major)
        write "global.json" (sprintf """{ "sdk": { "version": "%O", "rollForward": "disable" } }""" (Array.max sdks))

    /// Another machine: what is committed, in a folder of its own with nothing restored.
    member private _.CleanCopy () =
        let from = root
        root <- from + "-copy"
        if Directory.Exists root then Directory.Delete (root, true)
        for f in Directory.GetFiles (from, "*", SearchOption.AllDirectories) do
            let file = Path.GetRelativePath(from, f).Replace ('\\', '/')
            let committed = file = "global.json" || file.StartsWith "locks/" || (file.StartsWith "src/" && not (file.Contains "/obj/"))
            if committed then write file (File.ReadAllText f)

    /// An F# project that does not name a version of `FSharp.Core`: the SDK carries a package of its own for it
    /// (`FSharp/library-packs/`), not the file nuget.org has under that version.
    [<Test; Category("Integration")>]
    member x.``an F# project without a version of FSharp.Core builds on a clean machine``([<Values(8, 10, 11)>] sdk: int) =
        x.PinSdk sdk
        write "src/FLib/FLib.fsproj" (csproj "<TargetFramework>netstandard2.0</TargetFramework>" "<Compile Include=\"Lib.fs\" />")
        write "src/FLib/Lib.fs" "module FLib\nlet x = 1\n"
        x.Run "lock" [ ofProjects ] (Solution.lock ofProjects "Release")
        x.CleanCopy ()
        x.Run "build" [ ofProjects ] (Solution.build ofProjects "Release")
        Assert.That(has "out/Release/netstandard2.0/FLib/FLib.dll")

    /// NuGet does not fetch a package that is in the package folder already: the SDK's copy, left there by an earlier
    /// restore, is refused instead of recorded. The script may ask for that copy.
    [<Test; Category("Integration")>]
    member x.``the SDK's own FSharp.Core in the package folder is refused``([<Values(8, 10, 11)>] sdk: int) =
        x.PinSdk sdk
        write "src/FLib/FLib.fsproj" (csproj "<TargetFramework>netstandard2.0</TargetFramework>" "<Compile Include=\"Lib.fs\" />")
        write "src/FLib/Lib.fs" "module FLib\nlet x = 1\n"
        let own = [ "DisableImplicitLibraryPacksFolder", "false" ]
        let record properties = recipe {
            let! _ = Import.recordWith false { Import.RecordOptions.Default with Properties = properties } [ "src/FLib/FLib.fsproj" ]
            return () }
        let import properties = Project.import { Project.ImportOptions.Default with Projects = [ root </> "src/FLib/FLib.fsproj" ]; Frameworks = [ "netstandard2.0" ]; Properties = properties; Output = root </> "flib.json" }
        x.Run "sdk-copy" [] (record own)
        x.Run "sdk-copy-import" [] (import own)
        File.Delete (root </> "flib.json")
        let copy = Directory.GetDirectories (root </> ".packages/fsharp.core") |> Array.exactlyOne
        let version = Path.GetFileName copy
        Assert.That(Nuget.fromLibraryPacks (root </> ".packages") "FSharp.Core" version, Is.True)
        for label, body in [ "refused", Solution.lock ofProjects "Release"; "refused-import", import [] ] do
            let message = x.Fails label ofProjects body
            Assert.That(message, Does.Contain (sprintf "FSharp.Core %s in the package folder is the .NET SDK's own copy" version))
            Assert.That(message, Does.Contain (sprintf "/.packages/fsharp.core/%s' and import again" version))
        Assert.That(has "flib.json", Is.False)
        // as the message says
        for label, body in [ "again", Solution.lock ofProjects "Release"; "again-import", import [] ] do
            Directory.Delete (copy, true)
            x.Run label [ ofProjects ] body
            Assert.That((Nuget.readCache (root </> ".packages") "FSharp.Core" version).Source, Does.StartWith "https://")
        Assert.That(has "flib.json")

    /// A project for the .NET version of the SDK itself: the SDK reads which packages that .NET includes from its
    /// installed targeting pack, which the import hides (`PacksFrom = NuGet`). They are left out as in `dotnet build`.
    [<Test; Category("Integration")>]
    member x.``an application for the SDK's own .NET version``([<Values(10, 11)>] sdk: int) =
        x.PinSdk sdk
        let framework = sprintf "net%d.0" sdk
        // depends on System.Text.Json, a part of .NET
        write "src/App/App.csproj" (csproj (sprintf "<TargetFramework>%s</TargetFramework><OutputType>Exe</OutputType>" framework) "<PackageReference Include=\"Microsoft.Extensions.DependencyModel\" Version=\"8.0.0\" />")
        write "src/App/App.cs" "public static class P { public static int Main() => Microsoft.Extensions.DependencyModel.DependencyContext.Default == null ? 1 : 0; }\n"
        x.Run "lock" [ ofProjects ] (Solution.lock ofProjects "Release")
        let packages = (Lock.read (Roots.builtin root) (root </> "locks/App/Release.json")).Entries.Head.Packages |> List.map (fun p -> p.Id.ToLowerInvariant ())
        Assert.That(packages, Does.Contain "microsoft.extensions.dependencymodel")
        Assert.That(packages, Does.Contain "microsoft.netcore.app.ref", "the pack is still NuGet's")
        Assert.That(packages, Does.Not.Contain "system.text.json")
        x.CleanCopy ()
        x.Run "deploy" [ ofProjects ] (Solution.publish ofProjects "Release")
        Assert.That(has (sprintf "publish/Release/%s/App/App.dll" framework))
        Assert.That(has (sprintf "publish/Release/%s/App/Microsoft.Extensions.DependencyModel.dll" framework))
        Assert.That(has (sprintf "publish/Release/%s/App/System.Text.Json.dll" framework), Is.False)

    /// Descriptions in place of project files: the same calls, and the same check.
    [<Test; Category("Integration")>]
    member x.``descriptions: referenced projects first, stale like project files``() =
        // `A` sorts before what it references
        write "src/A/xake.project.json" (description "A" "fsharp" "A.fs" [ "Lib" ] "8.0.100")
        write "src/A/A.fs" "module A\nlet two = Lib.one + 1\n"
        write "src/Lib/xake.project.json" (description "Lib" "fsharp" "Lib.fs" [] "8.0.100")
        write "src/Lib/Lib.fs" "module Lib\nlet one = 1\n"
        let s = ofDescriptions
        x.Run "lock" [ s ] (Solution.lock s "Release")
        let lockText name = File.ReadAllText (root </> "locks" </> name </> "Release.json")
        let before = [ lockText "A"; lockText "Lib" ]
        Assert.That(before.[0], Does.Contain "\"Path\": \"$(ProjectRoot)/src/A/xake.project.json\"")
        Assert.That(before.[0], Does.Contain "\"Path\": \"$(ProjectRoot)/locks/Lib/Release.json\"")
        x.Run "build" [ s ] (Solution.build s "Release")
        Assert.That(has "out/Release/netstandard2.0/A/A.dll")
        x.Run "lock-same" [ s ] (Solution.lock s "Release")
        Assert.That([ lockText "A"; lockText "Lib" ], Is.EqualTo before)
        edit "src/Lib/xake.project.json" "8.0.100" "8.0.200"
        for label, body in [ "stale-build", Solution.build s "Release"; "stale-check", Solution.check s "Release" ] do
            Assert.That(x.Fails label s body, Does.Contain "/src/Lib/xake.project.json' changed since it was written; update the locks")
        x.Run "lock-again" [ s ] (Solution.lock s "Release")
        Assert.That(lockText "Lib", Does.Contain "fsharp.core/8.0.200/")
        x.Run "check" [ s ] (Solution.check s "Release")
        x.Run "build-again" [ s ] (Solution.build s "Release")

    /// Both kinds in one solution: a description may reference a project file.
    [<Test; Category("Integration")>]
    member x.``a description over a project file``() =
        write "src/Core/Core.csproj" (csproj "<TargetFramework>netstandard2.0</TargetFramework>" "")
        write "src/Core/Core.cs" "namespace Core { public static class G { public static int One => 1; } }\n"
        write "src/Lib/xake.project.json" (description "Lib" "fsharp" "Lib.fs" [ "Core" ] "8.0.100")
        write "src/Lib/Lib.fs" "module Lib\nlet two = Core.G.One + 1\n"
        let s = { Solution.Default with Projects = projects @ [ "src/*/xake.project.json" ] }
        x.Run "lock" [ s ] (Solution.lock s "Release")
        x.Run "build" [ s ] (Solution.build s "Release")
        Assert.That(has "out/Release/netstandard2.0/Lib/Lib.dll")

    /// Brands: one set of project files, two solutions. Nothing they write is shared.
    [<Test; Category("Integration")>]
    member x.``two solutions over the same projects``() =
        write "src/Core/Core.csproj" (csproj "<TargetFramework>netstandard2.0</TargetFramework>" "")
        write "src/Core/Core.cs" "public class C { }\n"
        let brand name =
            { ofProjects with
                Lock = sprintf "locks/%s/$(project)-$(configuration).json" name
                Output = sprintf "out/%s/$(configuration)/$(framework)/$(project)" name }
        let brands = [ brand "Acme"; brand "Globex" ]
        x.Run "lock" brands (recipe { for b in brands do do! Solution.lock b "Release" })
        x.Run "build" brands (recipe { for b in brands do do! Solution.build b "Release" })
        for b in [ "Acme"; "Globex" ] do
            Assert.That(has (sprintf "out/%s/Release/netstandard2.0/Core/Core.dll" b))
            Assert.That(File.ReadAllText (root </> "locks" </> b </> "Core-Release.json"),
                        Does.Contain (sprintf "$(ProjectRoot)/obj/xake/locks/%s/Core-Release/netstandard2.0/Release/Core.AssemblyInfo.cs" b))

    /// One folder for all outputs: the locks tell which project builds a file. A lock changed later rebuilds its
    /// own project only.
    [<Test; Category("Integration")>]
    member x.``flat outputs: build, docs, satellites, deploy``() =
        write "src/Core/Core.csproj" (csproj "<TargetFramework>netstandard2.0</TargetFramework><AssemblyName>Acme.Core</AssemblyName><GenerateDocumentationFile>true</GenerateDocumentationFile><NoWarn>CS1591</NoWarn>" "")
        write "src/Core/Core.cs" "namespace Core { public static class G { public static string Hi => \"hi\"; } }\n"
        for culture, text in [ "", "hello"; ".de", "hallo" ] do
            write (sprintf "src/Core/Strings%s.resx" culture) (sprintf "<root><resheader name=\"resmimetype\"><value>text/microsoft-resx</value></resheader><resheader name=\"version\"><value>2.0</value></resheader><data name=\"k\"><value>%s</value></data></root>" text)
        write "src/App/App.csproj" (csproj "<TargetFramework>net472</TargetFramework><OutputType>Exe</OutputType>" "<ProjectReference Include=\"../Core/Core.csproj\" />")
        write "src/App/App.cs" "public static class P { public static int Main() => Core.G.Hi.Length; }\n"
        write "src/Other/Other.csproj" (csproj "<TargetFramework>netstandard2.0</TargetFramework>" "")
        write "src/Other/Other.cs" "public class O { }\n"
        let s = { ofProjects with Output = "out/$(configuration)/$(framework)"; PublishMode = RunFolder.Link }
        x.Run "lock" [ s ] (Solution.lock s "Release")
        x.Run "check" [ s ] (Solution.check s "Release")
        x.Run "build" [ s ] (Solution.build s "Release")
        for f in [ "netstandard2.0/Acme.Core.dll"; "netstandard2.0/Acme.Core.xml"; "netstandard2.0/de/Acme.Core.resources.dll"; "netstandard2.0/Other.dll"; "net472/App.exe" ] do
            Assert.That(has ("out/Release/" + f), f)
        x.Run "deploy" [ s ] (Solution.publish s "Release")
        for f in [ "App.exe"; "Acme.Core.dll" ] do Assert.That(has ("publish/Release/net472/App/" + f), f)
        x.Run "doc" [ s ] (need [ "out/Release/netstandard2.0/Acme.Core.xml" ])
        Assert.That(x.Fails "nobody" s (need [ "out/Release/netstandard2.0/Nobody.dll" ]), Does.Contain "no project of the solution builds 'out/Release/netstandard2.0/Nobody.dll'")
        // a file built here that lies elsewhere now, and the layout as functions
        x.Run "asks" [ s ] (recipe {
            for file in [ "Acme.Core.dll"; "obfuscated/Acme.Core.dll"; "Acme.Core.xml"; "de/Acme.Core.resources.dll" ] do
                let! p = Solution.projectOf s { Configuration = "Release"; Framework = "netstandard2.0"; File = file }
                Assert.That((p.Name, p.Assembly, p.Lock "Release"), Is.EqualTo ("Core", "Acme.Core", "locks/Core/Release.json"), file)
            let! app = Solution.project s "app"
            Assert.That((app.Name, app.Assembly, app.Frameworks), Is.EqualTo ("App", "App", [ "net472" ]))
            Assert.That(app.Output "Release" "net472", Is.EqualTo "out/Release/net472")
            Assert.That(app.Publish "Release" "net472", Is.EqualTo "publish/Release/net472/App")
            Assert.That(app.File, Does.EndWith "/src/App/App.csproj")
            Assert.That(app.Folder, Does.EndWith "/src/App")
            Assert.That((Assert.Catch(fun () -> app.Lock "release" |> ignore)).Message, Is.EqualTo "'release' is not a configuration of the solution (Debug, Release); name it in Solution.Configurations") })
        Assert.That(x.Fails "asks-no-project" s (recipe {
                        let! _ = Solution.project s "Nobody"
                        return () }), Does.Contain "no project 'Nobody' in the solution or its References")
        Assert.That(x.Fails "asks-nobody" s (recipe {
                        let! _ = Solution.projectOf s { Configuration = "Release"; Framework = "net472"; File = "Acme.Core.dll" }
                        return () }), Does.Contain "no project of the solution builds 'Acme.Core.dll' for net472 in Release")
        // another lock is not an input of a target
        let stamp name = File.GetLastWriteTimeUtc (root </> "out/Release/netstandard2.0" </> name)
        let core, other = stamp "Acme.Core.dll", stamp "Other.dll"
        edit "src/Other/Other.csproj" "</TargetFramework>" "</TargetFramework><DefineConstants>MORE</DefineConstants>"
        x.Run "lock-other" [ s ] (Solution.lock s "Release")
        x.Run "build-other" [ s ] (Solution.build s "Release")
        Assert.That(stamp "Acme.Core.dll", Is.EqualTo core)
        Assert.That(stamp "Other.dll", Is.Not.EqualTo other)

    [<Test; Category("Integration")>]
    member x.``flat outputs: two projects with one file, and locks of another layout``() =
        write "src/A/xake.project.json" (description "A" "csharp" "*.cs" [] "")
        write "src/A/A.cs" "public class A { }\n"
        write "src/B/xake.project.json" (description "B" "csharp" "*.cs" [ "A" ] "")
        write "src/B/B.cs" "public class B : A { }\n"
        let flat = { ofDescriptions with Output = "out/$(configuration)/$(framework)" }
        x.Run "lock" [ flat ] (Solution.lock flat "Release")
        x.Run "build" [ flat ] (Solution.build flat "Release")
        Assert.That(has "out/Release/netstandard2.0/B.dll")
        // the locks name `out/Release/netstandard2.0/A.dll`
        for label, body in [ "check", Solution.check ofDescriptions "Release"; "build-other", Solution.build ofDescriptions "Release" ] do
            let message = x.Fails label ofDescriptions body
            Assert.That(message, Does.Contain "the lock 'locks/B/Release.json' names 'out/Release/netstandard2.0/A.dll', but Solution.Output puts it in 'out/Release/netstandard2.0/A'; update the locks")
        x.Run "lock-again" [ ofDescriptions ] (Solution.lock ofDescriptions "Release")
        x.Run "check-again" [ ofDescriptions ] (Solution.check ofDescriptions "Release")
        // one file of two projects
        write "src/B/xake.project.json" ((description "B" "csharp" "*.cs" [] "").Replace ("\"kind\"", "\"assemblyName\": \"A\", \"kind\""))
        write "src/B/B.cs" "public class B { }\n"
        x.Run "lock-one-file" [ flat ] (Solution.lock flat "Release")
        File.Delete (root </> "out/Release/netstandard2.0/A.dll")
        for label, body in [ "check-one-file", Solution.check flat "Release"; "rule-one-file", need [ "out/Release/netstandard2.0/A.dll" ] ] do
            Assert.That(x.Fails label flat body, Does.Contain "'A' and 'B' both build 'out/Release/netstandard2.0/A.dll'; add $(project) to Solution.Output, or rename one")

    /// The settings are read in the targets: a root of the script comes from a build variable.
    [<Test; Category("Integration")>]
    member x.``settings from a script variable``() =
        let sibling = root + "-sibling"
        if Directory.Exists sibling then Directory.Delete (sibling, true)
        Directory.CreateDirectory sibling |> ignore
        File.WriteAllText (sibling </> "Shared.cs", "public class Shared { }\n")
        write "src/Lib/Lib.csproj" (csproj "<TargetFramework>netstandard2.0</TargetFramework>" (sprintf "<Compile Include=\"%s/Shared.cs\" />" (sibling.Replace ('\\', '/'))))
        let settings = recipe {
            let! dir = Var.read<string> "SIBLING"
            return { Locks.Settings.Default with Roots = [ "$(Sibling)", Option.get dir ] } }
        let s = { ofProjects with Settings = settings }
        let run label dir body =
            xake {x.TestOptions with ProjectRoot = root; DbFileName = root </> ".xake"; FileLog = root </> (label + ".log"); ThrowOnError = true; ScriptVars = [ "CI", "off"; "SIBLING", dir ]; FileLogLevel = Loud} {
                want [ label ]
                rules ((label => body) :: Solution.rules s) }
        run "lock" sibling (Solution.lock s "Release")
        Assert.That(File.ReadAllText (root </> "locks/Lib/Release.json"), Does.Contain "$(Sibling)/Shared.cs")
        run "build" sibling (Solution.build s "Release")
        let built = File.ReadAllBytes (root </> "out/Release/netstandard2.0/Lib/Lib.dll")
        // the root moved: the target depends on the variable
        let moved = sibling + "2"
        if Directory.Exists moved then Directory.Delete (moved, true)
        Directory.CreateDirectory moved |> ignore
        File.WriteAllText (moved </> "Shared.cs", "public class Shared { }\n")
        Directory.Delete (sibling, true)
        run "build-moved" moved (Solution.build s "Release")
        Assert.That(built, Is.Not.Empty)
        Assert.That(has "out/Release/netstandard2.0/Lib/Lib.dll")

    /// A solution over another one: its projects reference the other's, whose locks and outputs are the other's.
    [<Test; Category("Integration")>]
    member x.``a solution that references another``([<Values(false, true)>] flat: bool) =
        write "main/Core/Core.csproj" (csproj "<TargetFramework>netstandard2.0</TargetFramework>" "")
        write "main/Core/Core.cs" "namespace Core { public static class G { public static string Hi => \"hi\"; } }\n"
        write "tools/Tool/Tool.csproj" (csproj "<TargetFramework>net8.0</TargetFramework><OutputType>Exe</OutputType>" "<ProjectReference Include=\"../../main/Core/Core.csproj\" />")
        write "tools/Tool/Tool.cs" "public static class P { public static int Main() => Core.G.Hi.Length; }\n"
        write "tools/Lib/xake.project.json" (description "Lib" "csharp" "*.cs" [ "Core" ] "")
        write "tools/Lib/Lib.cs" "public class L { public string Hi => Core.G.Hi; }\n"
        let last = if flat then "" else "/$(project)"
        let main = { Solution.Default with Projects = [ "main/*/*.csproj" ]; Lock = "main/locks/$(project)/$(configuration).json"; Output = "out/$(configuration)/$(framework)" + last }
        let tools =
            { main with
                Projects = [ "tools/*/*.csproj"; "tools/*/xake.project.json" ]
                Lock = "tools/locks/$(project)/$(configuration).json"
                Output = "out/$(configuration)/tools/$(framework)" + last
                Publish = "publish/$(configuration)/tools/$(framework)/$(project)"
                References = [ main ] }
        x.Run "lock" [ main; tools ] (recipe {
            do! Solution.lock main "Release"
            do! Solution.lock tools "Release" })
        Assert.That(File.Exists (root </> "tools/locks/Core/Release.json"), Is.False)
        x.Run "check" [ main; tools ] (Solution.check tools "Release")
        x.Run "deploy" [ main; tools ] (Solution.publish tools "Release")
        for f in [ "Tool.dll"; "Core.dll"; "Tool.deps.json" ] do Assert.That(has ("publish/Release/tools/net8.0/Tool/" + f), f)
        x.Run "build" [ main; tools ] (Solution.build tools "Release")
        let dir name = if flat then "" else name + "/"
        Assert.That(has (sprintf "out/Release/netstandard2.0/%sCore.dll" (dir "Core")))
        Assert.That(has (sprintf "out/Release/tools/netstandard2.0/%sLib.dll" (dir "Lib")))
        // the script's own import and packaging: the paths of both solutions
        x.Run "asks" [ main; tools ] (recipe {
            let! p = Solution.projectOf tools { Configuration = "Release"; Framework = "netstandard2.0"; File = "Core.dll" }
            Assert.That((p.Name, p.Lock "Release"), Is.EqualTo ("Core", "main/locks/Core/Release.json"))
            let! core = Solution.project tools "Core"
            Assert.That(core.Output "Release" "netstandard2.0", Is.EqualTo ("out/Release/netstandard2.0" + (if flat then "" else "/Core")))
            let! options = Solution.importOptions tools
            Assert.That(options.LockOf "Core" "Release", Is.EqualTo "main/locks/Core/Release.json")
            Assert.That(options.LockOf "Tool" "Release", Is.EqualTo "tools/locks/Tool/Release.json")
            Assert.That(options.LockOf "Tool" "Debug", Is.EqualTo "tools/locks/Tool/Debug.json", "no lock yet")
            Assert.That(options.Configurations, Is.EqualTo [ "Debug"; "Release" ])
            let before = File.ReadAllText (root </> "tools/locks/Tool/Release.json")
            let! _ = Import.recordWith false { options with Configurations = [ "Release" ]; DescriptionOf = fun _ -> "tools/locks/Tool/Release/xake.project.json" } [ "tools/Tool/Tool.csproj" ]
            Assert.That(File.ReadAllText (root </> "tools/locks/Tool/Release.json"), Is.EqualTo before, "the import by hand writes what Solution.lock does") })
        // without the reference the project is nobody's
        let alone = { tools with References = [] }
        File.Delete (root </> "publish/Release/tools/net8.0/Tool/.xake-run.txt")
        File.Delete (root </> ".xake")
        let message = (Assert.Catch(fun () -> x.Run "alone" [ main; alone ] (Solution.publish alone "Release"))).ToString ()
        Assert.That(message, Does.Contain "the referenced project 'Core' has no lock ('tools/locks/Core/Release.json')")

    /// One rule written by the script: a satellite of texts kept outside the project.
    [<Test; Category("Integration")>]
    member x.``a satellite rule with texts of the script``([<Values(false, true)>] flat: bool) =
        let resx text = sprintf "<root><resheader name=\"resmimetype\"><value>text/microsoft-resx</value></resheader><resheader name=\"version\"><value>2.0</value></resheader><data name=\"k\"><value>%s</value></data></root>" text
        write "src/Core/Core.csproj" (csproj "<TargetFramework>netstandard2.0</TargetFramework>" "")
        write "src/Core/Core.cs" "public class C { }\n"
        write "src/Core/Strings.resx" (resx "hello")
        write "texts/Core/Strings.fr.resx" (resx "bonjour")
        let s = { ofProjects with Output = "out/$(configuration)/$(framework)" + (if flat then "" else "/$(project)") }
        x.Run "lock" [ s ] (Solution.lock s "Release")
        let mutable asked = []
        let satellite = "out/Release/netstandard2.0" + (if flat then "" else "/Core") + "/fr/Core.resources.dll"
        xake {x.TestOptions with ProjectRoot = root; DbFileName = root </> ".xake"; FileLog = root </> "texts.log"; ThrowOnError = true; ScriptVars = [ "CI", "off" ]; FileLogLevel = Loud} {
            want [ satellite ]
            rules [
                (Solution.patterns s).Assembly ..> Solution.compile s
                (Solution.patterns s).Satellite ..> recipe {
                    let! t = Solution.target s
                    asked <- (t.Project.Name, t.Configuration, t.Framework, t.Project.Lock t.Configuration) :: asked
                    let folder = root </> "texts" </> t.Project.Name
                    let texts = resourceset { prefix t.Project.Name; basedir folder; includes "*.resx"; dynamic false }
                    do! Solution.satellite s { SatelliteInputs.Default with Resources = [ texts ] } }
            ]
        }
        Assert.That(asked, Is.EqualTo [ "Core", "Release", "netstandard2.0", "locks/Core/Release.json" ])
        Assert.That(has satellite)

    [<Test>]
    member _.``a path from its values, patterns from its names``() =
        let s = { ofProjects with Output = "out/(brand:{a,b})/$(configuration)/$(framework)"; Lock = "locks/(brand:{a,b})/$(project)/$(configuration).json"
                                  Publish = "publish/(brand:{a,b})/$(configuration)/$(framework)/$(project)" }
        let files = Solution.patterns s
        Assert.That(files.Assembly, Is.EqualTo "out/(brand:{a,b})/(configuration:{Debug,Release})/(framework:*)/(file:*).(ext:{dll,exe})")
        Assert.That(files.Docs, Is.EqualTo "out/(brand:{a,b})/(configuration:{Debug,Release})/(framework:*)/(file:*).xml")
        Assert.That(files.Satellite, Is.EqualTo "out/(brand:{a,b})/(configuration:{Debug,Release})/(framework:*)/(culture:*)/(file:*).resources.dll")
        Assert.That(files.Publish, Is.EqualTo "publish/(brand:{a,b})/(configuration:{Debug,Release})/(framework:*)/(project:*)/.xake-run.txt")
        Assert.That((Solution.patterns { ofProjects with Configurations = [ "Fast" ] }).Docs, Is.EqualTo "out/(configuration:Fast)/(framework:*)/(project:*)/(file:*).xml")
        Assert.That(Solution.path ofProjects.Publish { Project = "App"; Configuration = "Any"; Framework = "net8.0" }, Is.EqualTo "publish/Any/net8.0/App")
        let e = Assert.Catch(fun () -> Solution.path s.Output { Project = "App"; Configuration = "Release"; Framework = "net8.0" } |> ignore)
        Assert.That(e.Message, Does.Contain "the group (brand:..) has no value")

    /// Variants of one solution: one rule per kind of file, the variant a group of its path.
    [<Test; Category("Integration")>]
    member x.``variants: one rule per kind of file``() =
        write "src/Core/Core.csproj" (csproj "<TargetFramework>netstandard2.0</TargetFramework>" "")
        write "src/Core/Core.cs" "public class C { public static int One => 1; }\n"
        write "src/App/App.csproj" (csproj "<TargetFramework>net8.0</TargetFramework><OutputType>Exe</OutputType>" "<ProjectReference Include=\"../Core/Core.csproj\" />")
        write "src/App/App.cs" "public static class P { public static int Main() => C.One; }\n"
        let solution brand =
            { Solution.Default with
                Projects = projects
                Lock = sprintf "locks/%s/$(project)/$(configuration).json" brand
                Output = sprintf "out/%s/$(configuration)/$(framework)" brand
                Publish = sprintf "publish/%s/$(configuration)/$(framework)/$(project)" brand }
        let brands = [ "acme"; "globex" ]
        let variants = Map [ for b in brands -> b, solution b ]
        let files = Solution.patterns (solution "(brand:{acme,globex})")
        let variant = recipe {
            let! m = matched
            return variants[m["brand"]] }
        let run label (body: Solution -> Recipe<ExecContext, unit>) =
            xake {x.TestOptions with ProjectRoot = root; DbFileName = root </> ".xake"; FileLog = root </> (label + ".log"); ThrowOnError = true; ScriptVars = [ "CI", "off" ]; FileLogLevel = Loud} {
                want [ label ]
                rules [
                    label => recipe { for b in brands do do! body variants[b] }
                    files.Assembly ..> recipe {
                        let! s = variant
                        do! Solution.compile s }
                    files.Publish ..> recipe {
                        let! s = variant
                        do! Solution.publishFolder s }
                ] }
        run "lock" (fun s -> Solution.lock s "Release")
        run "publish" (fun s -> Solution.publish s "Release")
        for b in brands do
            for f in [ "App.dll"; "Core.dll" ] do Assert.That(has (sprintf "publish/%s/Release/net8.0/App/%s" b f), b + f)
        Assert.That((Assert.Catch(fun () -> run "wrong" (fun s -> Solution.build s "Relaese"))).ToString (),
                    Does.Contain "'Relaese' is not a configuration of the solution (Debug, Release); name it in Solution.Configurations")

    /// Masks of projects: an exclude, a root of the settings; a lock left by a project that is gone.
    [<Test; Category("Integration")>]
    member x.``projects under a root, one excluded, one gone``() =
        let sibling = root + "-s (x86)"
        if Directory.Exists sibling then Directory.Delete (sibling, true)
        for name in [ "A"; "B"; "Old" ] do
            Directory.CreateDirectory (sibling </> "src" </> name) |> ignore
            File.WriteAllText (sibling </> "src" </> name </> "xake.project.json", description name "csharp" "*.cs" [] "")
            File.WriteAllText (sibling </> "src" </> name </> "C.cs", sprintf "public class %s { }\n" name)
        let s =
            { Solution.Default with
                Projects = [ "$(Sibling)/src/*/xake.project.json"; "!$(Sibling)/src/Old/*" ]
                Settings = recipe { return { Locks.Settings.Default with Roots = [ "$(Sibling)", sibling ] } } }
        x.Run "lock" [ s ] (Solution.lock s "Release")
        Assert.That([ "A"; "B"; "Old" ] |> List.map (fun n -> has (sprintf "locks/%s/Release.json" n)), Is.EqualTo [ true; true; false ])
        x.Run "build" [ s ] (recipe {
            do! Solution.build s "Release"
            let! a = Solution.project s "A"
            Assert.That(a.Folder, Is.EqualTo ((Path.GetFullPath (sibling </> "src/A")).Replace ('\\', '/'))) })
        Assert.That(has "out/Release/netstandard2.0/A/A.dll")
        Directory.Delete (sibling </> "src/B", true)
        x.Run "check" [ s ] (Solution.check s "Release")
        Assert.That(File.ReadAllText (root </> "check.log"), Does.Contain "warning: the lock 'locks/B/Release.json' is of no project in Solution.Projects; delete it if the project is gone")
        let unknown = { s with Projects = [ "$(Nowhere)/*/xake.project.json" ] }
        Assert.That(x.Fails "unknown-root" unknown (Solution.check unknown "Release"),
                    Does.Contain "Solution.Projects: \"$(Nowhere)/*/xake.project.json\": unknown name $(Nowhere); a mask of projects knows the roots of Settings.Roots")

    [<Test>]
    member x.``two projects of one name, and a circle of references``() =
        write "src/A/xake.project.json" (description "Lib" "fsharp" "A.fs" [] "")
        write "src/B/xake.project.json" (description "lib" "fsharp" "B.fs" [] "")
        Assert.That(x.Fails "names" ofDescriptions (Solution.lock ofDescriptions "Release"), Does.Contain "two projects of the solution are named 'lib'")
        write "src/A/xake.project.json" (description "A" "fsharp" "A.fs" [ "B" ] "")
        write "src/B/xake.project.json" (description "B" "fsharp" "B.fs" [ "A" ] "")
        Assert.That(x.Fails "circle" ofDescriptions (Solution.lock ofDescriptions "Release"), Does.Contain "reference each other in a circle: 'A', 'B'")

    /// The rules written out, for a script that changes one.
    [<Test; Category("Integration")>]
    member x.``explicit rules``() =
        write "src/Lib/xake.project.json" (description "Lib" "csharp" "*.cs" [] "")
        write "src/Lib/C.cs" "public class C { }\n"
        let s = ofDescriptions
        x.Run "lock" [ s ] (Solution.lock s "Release")
        let mutable compiled = 0
        xake {x.TestOptions with ProjectRoot = root; DbFileName = root </> ".xake"; FileLog = root </> "explicit.log"; ThrowOnError = true; ScriptVars = [ "CI", "off" ]; FileLogLevel = Loud} {
            want [ "build" ]
            rules [
                "build" => Solution.build s "Release"
                (Solution.patterns s).Assembly ..> recipe {
                    compiled <- compiled + 1
                    do! Solution.compile s }
            ]
        }
        Assert.That(compiled, Is.EqualTo 1)
        Assert.That(has "out/Release/netstandard2.0/Lib/Lib.dll")
        // a path no solution describes
        xake {x.TestOptions with ProjectRoot = root; DbFileName = root </> ".xake"; FileLog = root </> "by-hand.log"; ThrowOnError = true; ScriptVars = [ "CI", "off" ]; FileLogLevel = Loud} {
            want [ "bin/Lib.dll" ]
            rules [ "bin/Lib.dll" ..> Locks.compileFrom { LockFile = "locks/Lib/Release.json"; Framework = "netstandard2.0"; Settings = Locks.Settings.Default } ]
        }
        Assert.That(has "bin/Lib.dll")
