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

    let projects = !! "src/*/*.csproj" + !! "src/*/*.fsproj"
    let ofProjects = { Solution.Default with Projects = projects }
    let ofDescriptions = { Solution.Default with Projects = !! "src/*/xake.project.json" }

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

    [<TestCase("locks/(project:*).json", "", "Solution.Locks = \"locks/(project:*).json\": the group (configuration:*) is missing; without it two builds would write the same file")>]
    [<TestCase("locks/(project:*)/(configuration:*)/(framework:*).json", "", "a lock holds every framework of its project, so (framework:*) cannot be in its path")>]
    [<TestCase("", "out/(configuration:*)/(framework:*)", "Solution.Outputs = \"out/(configuration:*)/(framework:*)\": the group (project:*) is missing")>]
    [<TestCase("", "out/(cfg:*)/(framework:*)/(project:*)", "unknown group (cfg:..); a solution knows (project:*), (configuration:*) and (framework:*)")>]
    member _.``a wrong path fails when the script starts``(locks: string, outputs: string, message: string) =
        let s =
            { Solution.Default with
                Locks = (if locks = "" then Solution.Default.Locks else locks)
                Outputs = (if outputs = "" then Solution.Default.Outputs else outputs) }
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
        x.Run "deploy" [ s ] (Solution.deploy s "Release")
        for f in [ "net8.0/App/App.dll"; "net8.0/App/Core.dll"; "net8.0/App/App.runtimeconfig.json"; "net472/Tool/Tool.exe" ] do
            Assert.That(has ("run/Release/" + f), f)
        Assert.That(Directory.Exists (root </> "run/Release/netstandard2.0"), Is.False, "a library has no run folder")
        // the project file says something else now
        edit "src/Core/Core.csproj" "CS1591" "CS1591;CS0168"
        for label, body in [ "stale-build", Solution.build s "Release"; "stale-check", Solution.check s "Release" ] do
            Assert.That(x.Fails label s body, Does.Contain "/src/Core/Core.csproj' changed since the import that wrote it; run the import again")
        x.Run "lock-again" [ s ] (Solution.lock s "Release")
        x.Run "build-again" [ s ] (Solution.build s "Release")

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
        let s = { Solution.Default with Projects = projects + !! "src/*/xake.project.json" }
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
                Locks = sprintf "locks/%s/(project:*)-(configuration:*).json" name
                Outputs = sprintf "out/%s/(configuration:*)/(framework:*)/(project:*)" name }
        let brands = [ brand "Acme"; brand "Globex" ]
        x.Run "lock" brands (recipe { for b in brands do do! Solution.lock b "Release" })
        x.Run "build" brands (recipe { for b in brands do do! Solution.build b "Release" })
        for b in [ "Acme"; "Globex" ] do
            Assert.That(has (sprintf "out/%s/Release/netstandard2.0/Core/Core.dll" b))
            Assert.That(File.ReadAllText (root </> "locks" </> b </> "Core-Release.json"),
                        Does.Contain (sprintf "$(ProjectRoot)/obj/xake/locks/%s/Core-Release/netstandard2.0/Release/Core.AssemblyInfo.cs" b))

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
                s.Outputs + "/*.dll" ..> recipe {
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
