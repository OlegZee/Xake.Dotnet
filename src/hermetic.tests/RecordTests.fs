namespace Tests

open System
open System.IO
open System.Diagnostics
open NUnit.Framework

open Xake
open Xake.Dotnet
open Xake.Hermetic.Dotnet

/// msbuild sorts a glob's files ordinally ignoring case on the OS's spelling: these are the
/// orders `dotnet msbuild -getItem:Compile` gave on macOS and on Windows (SDK 8.0.427/8.0.428)
/// for the same files, plus a folder beside a longer file name (`Models/`, `ModelsExt.cs`).
module SourceOrderProbe =
    let mac =
        [ "1n.cs"; "ab.cs"; "Abc.cs"; "Abc/x.cs"; "Abc/Y.cs"; "Alpha.cs"; "a_b.cs"; "a_b/k.cs"; "B.cs"
          "lower/m.cs"; "Lower2.cs"; "Models/A.cs"; "ModelsExt.cs"; "Zed.cs"; "Zed/a.cs"; "Zed/Inner/q.cs"; "zeta.cs"; "_u.cs" ]
    let windows =
        [ "1n.cs"; "ab.cs"; "Abc.cs"; "Abc/x.cs"; "Abc/Y.cs"; "Alpha.cs"; "a_b.cs"; "a_b/k.cs"; "B.cs"
          "Lower2.cs"; "lower/m.cs"; "ModelsExt.cs"; "Models/A.cs"; "Zed.cs"; "Zed/a.cs"; "Zed/Inner/q.cs"; "zeta.cs"; "_u.cs" ]
    /// msbuild's sort with `separator`
    let sortWith (separator: char) (files: string list) =
        files |> List.sortWith (fun a b -> String.Compare (a.Replace ('/', separator), b.Replace ('/', separator), StringComparison.OrdinalIgnoreCase))

/// The portable names of a recorded entry (`Lock.Identity`), the lock format 2 that writes
/// them, and the host-string check of `Import.record`. Pure: no msbuild.
[<TestFixture>]
type ``Recorded lock identities``() =

    let roots =
        [ "$(NuGetPackageRoot)", "/r/pkgs"; "$(ProjectRoot)", "/r/proj"; "$(DotnetRoot)", "/r/dotnet"; "$(Sibling)", "/r/sibling" ]
    let lib : Lock.ProjectOutput = { Name = "Lib"; Configuration = "Release"; Framework = "netstandard2.0"; Path = "/r/proj/out/Release/netstandard2.0/Lib/Lib.dll" }
    let context : Lock.Identity.Context = { Roots = roots; Sdk = "8.0.425"; Projects = [ lib ] }

    [<Test>]
    member x.``a file is named by its package, pack, SDK or project, else by its root``() =
        let name = Lock.Identity.ofPath context
        Assert.That(name "/r/pkgs/system.memory/4.5.5/lib/net461/System.Memory.dll", Is.EqualTo (Some "pkg:system.memory/4.5.5/lib/net461/System.Memory.dll"))
        Assert.That(name "/r/dotnet/packs/Microsoft.NETCore.App.Ref/8.0.11/ref/net8.0/System.Runtime.dll",
                    Is.EqualTo (Some "pack:microsoft.netcore.app.ref/8.0.11/ref/net8.0/System.Runtime.dll"))
        // the same pack downloaded into the package folder: the same identity
        Assert.That(name "/r/pkgs/microsoft.netcore.app.ref/8.0.11/ref/net8.0/System.Runtime.dll",
                    Is.EqualTo (Some "pack:microsoft.netcore.app.ref/8.0.11/ref/net8.0/System.Runtime.dll"))
        Assert.That(name "/r/dotnet/sdk/8.0.425/Roslyn/bincore/csc.dll", Is.EqualTo (Some "sdk:Roslyn/bincore/csc.dll"))
        Assert.That(name "/r/proj/out/Release/netstandard2.0/Lib/Lib.dll", Is.EqualTo (Some "project:Lib"))
        Assert.That(name "/r/proj/lib/Native.dll", Is.EqualTo (Some "$(ProjectRoot)/lib/Native.dll"))
        Assert.That(name "/r/sibling/bin/Tool.dll", Is.EqualTo (Some "$(Sibling)/bin/Tool.dll"))
        // another SDK than the entry's, a file of the .NET root outside packs and sdk, a file anywhere else
        Assert.That(name "/r/dotnet/sdk/9.0.100/Roslyn/bincore/csc.dll", Is.EqualTo None)
        Assert.That(name "/r/dotnet/shared/Microsoft.NETCore.App/8.0.11/System.Runtime.dll", Is.EqualTo None)
        Assert.That(name "/opt/elsewhere/X.dll", Is.EqualTo None)

    [<Test>]
    member x.``an identity is the file on this machine; a pack missing from the .NET root is the package``() =
        let path = Lock.Identity.toPath context
        Assert.That(path "pkg:system.memory/4.5.5/lib/net461/System.Memory.dll", Is.EqualTo "/r/pkgs/system.memory/4.5.5/lib/net461/System.Memory.dll")
        // /r/dotnet/packs does not exist here: the package of that name in the package folder
        Assert.That(path "pack:microsoft.netcore.app.ref/8.0.11/ref/net8.0/System.Runtime.dll",
                    Is.EqualTo "/r/pkgs/microsoft.netcore.app.ref/8.0.11/ref/net8.0/System.Runtime.dll")
        Assert.That(path "sdk:Roslyn/bincore/csc.dll", Is.EqualTo "/r/dotnet/sdk/8.0.425/Roslyn/bincore/csc.dll")
        Assert.That(path "project:Lib", Is.EqualTo lib.Path)
        Assert.That(path "$(ProjectRoot)/lib/Native.dll", Is.EqualTo "/r/proj/lib/Native.dll")

    member private x.Recorded (references: string list) : Lock.Entry =
        let c =
            { Csc.ofArgs ([ "/noconfig"; "/target:library" ] @ (references |> List.map (fun r -> "/reference:" + r)) @ [ "/r/proj/src/A.cs" ]) with
                Name = "App"; Framework = "net8.0"; Directory = "/r/proj/src" }
        let c =
            { c with
                Dependencies =
                    { c.Dependencies with
                        Compiler = { Tool = "csc"; Path = "/r/dotnet/sdk/8.0.425/Roslyn/bincore/csc.dll"; Sha256 = ""; Version = "4.8.0" }
                        References = c.Dependencies.References |> List.map (fun r -> if r.Path = lib.Path then r else { r with Sha256 = "ab" })
                        Analyzers = [ { Path = "/r/dotnet/packs/Microsoft.NETCore.App.Ref/8.0.11/analyzers/dotnet/cs/Gen.dll"; Sha256 = "cd" } ] } }
        { Lock.ofCsc c with
            Evaluation = { Lock.Evaluation.Empty with Project = "/r/proj/src/App.csproj"; ProjectRefs = [ "Lib" ]; Sdk = "8.0.425" }
            Prerequisites = [ { Kind = Lock.DotnetSdk; Version = "8.0.425"; Pin = "$(ProjectRoot)/global.json" } ]
            Recorded = Some { Projects = [ lib ]; Masks = [ "/r/proj/src/**/*.cs"; "!/r/proj/src/obj/**/*" ]; Placed = None; App = None; Markup = []; Satellites = None } }

    [<Test>]
    member x.``a recorded entry is written with identities and the Recorded section, and reads back to paths``() =
        let entry = x.Recorded [ lib.Path; "/r/pkgs/system.memory/4.5.5/lib/net461/System.Memory.dll" ]
        let text = Lock.format roots { Configuration = "Release"; Properties = []; Entries = [ entry ] }
        Assert.That(text, Does.StartWith "{\n  \"Format\": 2,\n")
        Assert.That(text, Does.Contain "{ \"Id\": \"project:Lib\", \"Sha256\": \"\" }")
        Assert.That(text, Does.Contain "{ \"Id\": \"pkg:system.memory/4.5.5/lib/net461/System.Memory.dll\", \"Sha256\": \"ab\" }")
        Assert.That(text, Does.Contain "\"Compiler\": { \"Tool\": \"csc\", \"Id\": \"sdk:Roslyn/bincore/csc.dll\"")
        Assert.That(text, Does.Contain "{ \"Id\": \"pack:microsoft.netcore.app.ref/8.0.11/analyzers/dotnet/cs/Gen.dll\", \"Sha256\": \"cd\" }")
        Assert.That(text, Does.Contain "\"By\": \"msbuild\"")
        Assert.That(text, Does.Contain "\"$(ProjectRoot)/src/**/*.cs\"")
        Assert.That(text, Does.Contain "{ \"Name\": \"Lib\", \"Configuration\": \"Release\", \"Framework\": \"netstandard2.0\", \"Path\": \"$(ProjectRoot)/out/Release/netstandard2.0/Lib/Lib.dll\" }")
        Assert.That(text, Does.Not.Contain "/r/")
        let back = Lock.parse roots text
        let e = back.Entries.Head
        Assert.That(e.Recorded.Value.Projects, Is.EqualTo entry.Recorded.Value.Projects)
        Assert.That(e.Recorded.Value.Masks, Is.EqualTo entry.Recorded.Value.Masks)
        // one source, in the masks' place: nothing is placed
        Assert.That(e.Recorded.Value.Placed, Is.EqualTo (Some ([]: (string * string) list)))
        Assert.That(e.Dependencies.References |> List.map (fun r -> r.Path), Is.EqualTo [ lib.Path; "/r/pkgs/system.memory/4.5.5/lib/net461/System.Memory.dll" ])
        Assert.That(e.Dependencies.Compiler.Path, Is.EqualTo "/r/dotnet/sdk/8.0.425/Roslyn/bincore/csc.dll")
        // the pack is not installed here: it reads as the package
        Assert.That(e.Dependencies.Analyzers.Head.Path, Is.EqualTo "/r/pkgs/microsoft.netcore.app.ref/8.0.11/analyzers/dotnet/cs/Gen.dll")
        // read on a machine without the pack, written again: the same text
        Assert.That(Lock.format roots back, Is.EqualTo text)
        // no XAML: no `Markup` key, as before it existed
        Assert.That(text, Does.Not.Contain "\"Markup\"")
        Assert.That(e.Recorded.Value.Markup, Is.Empty)
        // no culture resources: no `Satellites` key, as before it existed
        Assert.That(text, Does.Not.Contain "\"Satellites\"")
        Assert.That(e.Recorded.Value.Satellites, Is.EqualTo None)

    [<Test>]
    member x.``a WPF entry's Markup is written in the Recorded section and reads back``() =
        let entry = x.Recorded [ lib.Path ]
        let markup = [ "Lib, Version=1.2.0.0, Culture=neutral, PublicKeyToken=null" ]
        let entry = { entry with Recorded = Some { entry.Recorded.Value with Markup = markup } }
        let text = Lock.format roots { Configuration = "Release"; Properties = []; Entries = [ entry ] }
        Assert.That(text, Does.Contain "\"Markup\": [\n          \"Lib, Version=1.2.0.0, Culture=neutral, PublicKeyToken=null\"\n        ]")
        let back = Lock.parse roots text
        Assert.That(back.Entries.Head.Recorded.Value.Markup, Is.EqualTo markup)
        Assert.That(Lock.format roots back, Is.EqualTo text)

    [<Test>]
    member x.``an entry's Satellites are written in the Recorded section and read back``() =
        let entry = x.Recorded [ lib.Path ]
        let satellites : Lock.Satellites =
            { Cultures =
                [ "ja", [ { File = "/r/proj/src/Strings.ja.resx"; Compiled = "/r/proj/src/obj/App.Strings.ja.resources"; Name = "App.Strings.ja.resources" } ]
                  "zh-CN", [ { File = "/r/proj/src/Strings.zh-CN.resx"; Compiled = "/r/proj/src/obj/App.Strings.zh-CN.resources"; Name = "App.Strings.zh-CN.resources" }
                             { File = "/r/proj/src/Logo.zh-CN.png"; Compiled = ""; Name = "App.Logo.png" } ] ] }
        let entry = { entry with Recorded = Some { entry.Recorded.Value with Satellites = Some satellites } }
        let text = Lock.format roots { Configuration = "Release"; Properties = []; Entries = [ entry ] }
        Assert.That(text, Does.Contain "\"Satellites\": {\n          \"Cultures\": {\n            \"ja\": [\n              { \"File\": \"$(ProjectRoot)/src/Strings.ja.resx\", \"Compiled\": \"$(ProjectRoot)/src/obj/App.Strings.ja.resources\", \"Name\": \"App.Strings.ja.resources\" }\n            ]")
        // the cultures only: the compile is composed at build time
        Assert.That(text, Does.Match "\"Satellites\": \\{\\n\\s*\"Cultures\": \\{")
        Assert.That(text, Does.Not.Contain "\"Attributes\"")
        Assert.That(text, Does.Not.Contain "/r/")
        let back = Lock.parse roots text
        Assert.That(back.Entries.Head.Recorded.Value.Satellites, Is.EqualTo (Some satellites))
        Assert.That(Lock.format roots back, Is.EqualTo text)

    [<Test>]
    member x.``a 4.3.0 preview's Options, References and Attributes are read past and not written again``() =
        let entry = x.Recorded [ lib.Path ]
        let satellites : Lock.Satellites =
            { Cultures = [ "ja", [ { File = "/r/proj/src/Strings.ja.resx"; Compiled = "/r/proj/src/obj/App.Strings.ja.resources"; Name = "App.Strings.ja.resources" } ] ] }
        let entry = { entry with Recorded = Some { entry.Recorded.Value with Satellites = Some satellites } }
        let text = Lock.format roots { Configuration = "Release"; Properties = []; Entries = [ entry ] }
        // what a preview wrote before `Cultures`
        let preview =
            text.Replace (
                "\"Satellites\": {\n",
                "\"Satellites\": {\n          \"Options\": [\n            \"/noconfig\",\n            \"/keyfile:$(ProjectRoot)/src/key.snk\",\n            \"/target:library\"\n          ],\n"
                + "          \"References\": [\n            \"mscorlib\",\n            \"netstandard\"\n          ],\n"
                + "          \"Attributes\": [\n            \"System.Reflection.AssemblyVersionAttribute(\\\"$(Version)\\\")\"\n          ],\n")
        Assert.That(preview, Does.Contain "\"Attributes\"")
        let back = Lock.parse roots preview
        Assert.That(back.Entries.Head.Recorded.Value.Satellites, Is.EqualTo (Some satellites))
        Assert.That(Lock.format roots back, Is.EqualTo text)

    [<Test>]
    member x.``mapText leaves a satellite's resources alone``() =
        let entry = x.Recorded [ lib.Path ]
        let satellites : Lock.Satellites = { Cultures = [ "ja", [ { File = "/r/proj/1.2.3-m/S.ja.resx"; Compiled = ""; Name = "1.2.3-m.S.ja.resources" } ] ] }
        let entry = { entry with Recorded = Some { entry.Recorded.Value with Satellites = Some satellites } }
        let mapped = entry |> Lock.mapText (fun t -> t.Replace ("1.2.3-m", "$(Version)"))
        Assert.That(mapped.Recorded.Value.Satellites, Is.EqualTo (Some satellites))

    [<Test>]
    member x.``the BAML's AssemblyInfo records are its assembly names; a byte 0x1C elsewhere is not``() =
        let record (id: int16) (name: string) =
            let text = Text.Encoding.UTF8.GetBytes name
            // the size counts its own byte, the id and the length-prefixed name
            let size = 1 + 2 + 1 + text.Length
            [| yield 0x1Cuy; yield byte size; yield! BitConverter.GetBytes id; yield byte text.Length; yield! text |]
        let header = [| yield! BitConverter.GetBytes 12; yield! Text.Encoding.Unicode.GetBytes "MSBAML"; yield! Array.create 12 0uy |]
        let baml =
            Array.concat
                [ header
                  [| 0x01uy; 0uy; 0xFFuy; 0xFFuy; 0xFFuy; 0xFFuy; 0uy |]
                  record 0s "Wpf, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null"
                  // a 0x1C inside another record, its "size" not what follows
                  [| 0x1Cuy; 0x05uy; 0uy; 0uy; 0x02uy; 0x41uy; 0x42uy |]
                  record 1s "Lib, Version=2.0.0.0, Culture=neutral, PublicKeyToken=0123456789abcdef"
                  // a name without a version is no assembly reference
                  record 2s "NotAnAssembly"
                  record 0s "Wpf, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null" ]
        Assert.That(Baml.assemblyNames baml,
                    Is.EqualTo [ "Wpf, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null"
                                 "Lib, Version=2.0.0.0, Culture=neutral, PublicKeyToken=0123456789abcdef" ])
        Assert.That(Baml.sameIdentity "Lib, Version=2.0.0.0, Culture=neutral, PublicKeyToken=null" "lib, Version=2.0.0.0, Culture=neutral, PublicKeyToken=null", Is.True)
        Assert.That(Baml.sameIdentity "Lib, Version=2.0.0.0, Culture=neutral, PublicKeyToken=null" "Lib, Version=2.1.0.0, Culture=neutral, PublicKeyToken=null", Is.False)

    [<Test>]
    member x.``a recorded entry's SDK prerequisite follows its content``() =
        let sdk : Lock.Prerequisite = { Kind = Lock.DotnetSdk; Version = "8.0.425"; Pin = "$(ProjectRoot)/global.json" }
        let derive (e: Lock.Entry) = (Lock.withRecordedPrerequisites "/r/dotnet" "$(ProjectRoot)/global.json" e).Prerequisites
        // the SDK's compiler: the SDK that recorded it, the pin kept
        let onSdk = x.Recorded [ "/r/pkgs/system.memory/4.5.5/lib/net461/System.Memory.dll" ]
        Assert.That(derive { onSdk with Prerequisites = [] }, Is.EqualTo [ sdk ])
        Assert.That((Lock.withRecordedPrerequisites "/r/dotnet" "other" onSdk).Prerequisites, Is.EqualTo [ sdk ])
        // the toolset compiler and package analyzers: nothing under sdk/, no prerequisite
        let onPackages =
            { onSdk with
                Compilation =
                    match onSdk.Compilation with
                    | Lock.Compilation.Csc c ->
                        Lock.Compilation.Csc
                            { c with
                                Dependencies =
                                    { c.Dependencies with
                                        Compiler = { c.Dependencies.Compiler with Path = "/r/pkgs/microsoft.net.compilers.toolset/4.11.0/tasks/netcore/bincore/csc.dll"; Sha256 = "ef" }
                                        Analyzers = [ { Path = "/r/pkgs/microsoft.codeanalysis.netanalyzers/8.0.0/analyzers/dotnet/cs/Microsoft.CodeAnalysis.NetAnalyzers.dll"; Sha256 = "01" } ] } }
                    | other -> other }
        Assert.That(derive onPackages, Is.Empty)
        // a file of the SDK anywhere on the command line (an analyzer config) brings it back
        let withConfig =
            { onPackages with
                Compilation =
                    match onPackages.Compilation with
                    | Lock.Compilation.Csc c -> Lock.Compilation.Csc { c with Options = c.Options @ [ "/analyzerconfig:/r/dotnet/sdk/8.0.425/Sdks/Microsoft.NET.Sdk/analyzers/build/config/analysislevel_8_default.globalconfig" ] }
                    | other -> other }
        Assert.That(derive withConfig, Is.EqualTo [ sdk ])
        // the SDK's apphost (no runtime identifier): a build takes it from that SDK
        let app : Lock.App = { OutputType = "Exe"; Host = Some Lock.SdkHost; Files = []; Copy = []; Content = []; Related = []; BindingRedirects = false }
        let withHost = { onPackages with Recorded = onPackages.Recorded |> Option.map (fun r -> { r with App = Some app }) }
        Assert.That(derive withHost, Is.EqualTo [ sdk ])
        // a pack's apphost (an explicit runtime identifier) is written through the SDK's HostModel too
        let packHost = { app with Host = Some (Lock.PackHost ("win-x64", { Path = "/r/pkgs/microsoft.netcore.app.host.win-x64/8.0.11/runtimes/win-x64/native/apphost.exe"; Sha256 = "aa" })) }
        let withPackHost = { onPackages with Recorded = onPackages.Recorded |> Option.map (fun r -> { r with App = Some packHost }) }
        Assert.That(derive withPackHost, Is.EqualTo [ sdk ])
        // an application without an apphost does not
        let noHost = { onPackages with Recorded = onPackages.Recorded |> Option.map (fun r -> { r with App = Some { app with Host = None } }) }
        Assert.That(derive noHost, Is.Empty)
        // a composed entry (not recorded) is left as it is
        let composed = { onPackages with Recorded = None; Prerequisites = [ sdk ] }
        Assert.That(derive composed, Is.EqualTo [ sdk ])
        // the probe: a .NET root without that SDK fails the replay, one without a prerequisite passes
        let empty = Path.Combine (Path.GetTempPath (), "xake-empty-dotnet-" + string (Guid.NewGuid ()))
        Directory.CreateDirectory (Path.Combine (empty, "sdk")) |> ignore
        try
            Assert.That(Lock.unmetPrerequisitesAt (Some empty) onSdk, Has.Length.EqualTo 1)
            Assert.That((Lock.unmetPrerequisitesAt (Some empty) onSdk).Head, Does.Contain "the lock needs the .NET SDK 8.0.425")
            Assert.That(Lock.unmetPrerequisitesAt (Some empty) { onPackages with Prerequisites = derive onPackages }, Is.Empty)
        finally
            Directory.Delete (empty, true)

    [<Test>]
    member x.``packs from NuGet by default: a pack root that does not exist; Installed passes none``() =
        let options = { Import.RecordOptions.Default with Properties = [ "Brand", "Globex" ]; NetFxReferenceAssemblies = Import.NetFxReferenceAssemblies.Installed }
        Assert.That(Import.RecordOptions.Default.PacksFrom, Is.EqualTo Import.NuGet)
        let globals = Import.recordGlobals "/r/proj" options
        Assert.That(globals, Is.EqualTo [ "NuGetAudit", "false"; "DisableImplicitLibraryPacksFolder", "true"; "NetCoreTargetingPackRoot", "/r/proj/obj/xake/no-installed-packs"; "Brand", "Globex" ])
        Assert.That(Import.recordGlobals "/r/proj/" options, Is.EqualTo globals)
        Assert.That(Import.recordGlobals "/r/proj" { options with PacksFrom = Import.Installed }, Is.EqualTo [ "NuGetAudit", "false"; "DisableImplicitLibraryPacksFolder", "true"; "Brand", "Globex" ])
        // the script's own value wins
        let own = { options with Properties = [ "netcoretargetingpackroot", "/opt/packs" ] }
        Assert.That(Import.recordGlobals "/r/proj" own, Is.EqualTo [ "NuGetAudit", "false"; "DisableImplicitLibraryPacksFolder", "true"; "netcoretargetingpackroot", "/opt/packs" ])

    [<Test>]
    member x.``netfx reference assemblies from the package by default: version, root hidden; Installed passes none``() =
        let options = { Import.RecordOptions.Default with PacksFrom = Import.Installed; Properties = [ "Brand", "Globex" ] }
        Assert.That(options.NetFxReferenceAssemblies, Is.EqualTo Import.NetFxReferenceAssemblies.Package)
        Assert.That(Import.recordGlobals "/r/proj/" options,
                    Is.EqualTo [ "NuGetAudit", "false"; "DisableImplicitLibraryPacksFolder", "true"
                                 "AutomaticallyUseReferenceAssemblyPackages", "true"
                                 "MicrosoftNETFrameworkReferenceAssembliesLatestPackageVersion", "1.0.3"
                                 "XakeNetFxReferenceRoot", "/r/proj/obj/xake/no-installed-netfx/"
                                 "Brand", "Globex" ])
        Assert.That(Import.recordGlobals "/r/proj" { options with NetFxReferenceAssembliesVersion = "1.0.2" }
                    |> List.contains ("MicrosoftNETFrameworkReferenceAssembliesLatestPackageVersion", "1.0.2"))
        Assert.That(Import.recordGlobals "/r/proj" { options with NetFxReferenceAssemblies = Import.NetFxReferenceAssemblies.Installed },
                    Is.EqualTo [ "NuGetAudit", "false"; "DisableImplicitLibraryPacksFolder", "true"; "Brand", "Globex" ])
        // the script's own value wins
        let own = { options with Properties = [ "microsoftnetframeworkreferenceassemblieslatestpackageversion", "1.0.0" ] }
        Assert.That(Import.recordGlobals "/r/proj" own |> List.map fst,
                    Is.EqualTo [ "NuGetAudit"; "DisableImplicitLibraryPacksFolder"; "AutomaticallyUseReferenceAssemblyPackages"; "XakeNetFxReferenceRoot"; "microsoftnetframeworkreferenceassemblieslatestpackageversion" ])

    [<Test>]
    member x.``a pack identity is the copy whose hash the lock recorded, installed or the package's``() =
        let dir = Path.Combine (Path.GetTempPath (), "xake-pack-candidates-" + string (Guid.NewGuid ()))
        let write (path: string) (text: string) =
            Directory.CreateDirectory (Path.GetDirectoryName path) |> ignore
            File.WriteAllText (path, text)
            path.Replace ('\\', '/')
        try
            let dotnet, pkgs = (Path.Combine (dir, "dotnet")).Replace ('\\', '/'), (Path.Combine (dir, "pkgs")).Replace ('\\', '/')
            let installed = write (Path.Combine (dotnet, "packs", "Microsoft.NETCore.App.Ref", "8.0.11", "ref", "net8.0", "X.dll")) "installed, unsigned"
            let package = write (Path.Combine (pkgs, "microsoft.netcore.app.ref", "8.0.11", "ref", "net8.0", "X.dll")) "the package's, signed"
            let context : Lock.Identity.Context = { Roots = [ "$(DotnetRoot)", dotnet; "$(NuGetPackageRoot)", pkgs ]; Sdk = ""; Projects = [] }
            let identity = "pack:microsoft.netcore.app.ref/8.0.11/ref/net8.0/X.dll"
            let resolve = Lock.Identity.toPathHashed context identity
            let shaOf = Xake.Dotnet.Hash.sha256
            // the lock recorded the package's copy while packs/ holds another file of that name
            Assert.That(resolve (shaOf package), Is.EqualTo package)
            // and the reverse: the installed pack's
            Assert.That(resolve (shaOf installed), Is.EqualTo installed)
            // no hash: the installed pack, as toPath
            Assert.That(resolve "", Is.EqualTo installed)
            Assert.That(Lock.Identity.toPath context identity, Is.EqualTo installed)
            // neither: the package's copy (the restore fetches it), and the replay names both
            Assert.That(resolve "00", Is.EqualTo package)
            let c = { Csc.ofArgs [ "/noconfig"; "/reference:" + package; "/r/proj/A.cs" ] with Name = "App"; Framework = "net8.0"; Directory = "/r/proj" }
            let c = { c with Dependencies = { c.Dependencies with References = c.Dependencies.References |> List.map (fun r -> { r with Sha256 = "00" }) } }
            let entry = { Lock.ofCsc c with Recorded = Some { Projects = []; Masks = []; Placed = None; App = None; Markup = []; Satellites = None } }
            match Lock.packMismatches (Some dotnet) pkgs entry with
            | [ message ] ->
                Assert.That(message, Does.Contain identity)
                Assert.That(message, Does.Contain (sprintf "'%s' (%s)" installed (shaOf installed)))
                Assert.That(message, Does.Contain (sprintf "'%s' (%s)" package (shaOf package)))
            | other -> Assert.Fail (sprintf "expected one message, got %A" other)
            // the recorded copy: nothing to say
            let matching = { entry with Compilation = Lock.Compilation.Csc { c with Dependencies = { c.Dependencies with References = c.Dependencies.References |> List.map (fun r -> { r with Sha256 = shaOf package }) } } }
            Assert.That(Lock.packMismatches (Some dotnet) pkgs matching, Is.Empty)
        finally
            Directory.Delete (dir, true)

    [<Test>]
    member x.``sources msbuild globbed on Windows are recorded in the order of macOS``() =
        let masks = [ "/r/proj/**/*.cs"; "/r/shared/Link.cs"; "!/r/proj/obj/**/*" ]
        let gen = "/r/proj/obj/xake/App.AssemblyInfo.cs"
        let isGen = (=) gen
        // the model: each OS's order is the masks' order on its spelling
        let inProj = List.map ((+) "/r/proj/")
        let windowsKey (f: string) = f.Replace ('/', '\\')
        Assert.That(Lock.canonicalSourcesBy windowsKey masks (inProj SourceOrderProbe.mac), Is.EqualTo (inProj SourceOrderProbe.windows))
        Assert.That(Lock.canonicalSources masks (inProj SourceOrderProbe.windows), Is.EqualTo (inProj SourceOrderProbe.mac))
        // msbuild's lists: an explicit Z.cs first (out of the masks' order), the link, the generated file
        let compiled order = [ "/r/proj/zz/Z.cs" ] @ inProj order @ [ "/r/shared/Link.cs"; gen ]
        let mac, windows = compiled SourceOrderProbe.mac, compiled SourceOrderProbe.windows
        Assert.That(Lock.portableSources masks '\\' isGen windows, Is.EqualTo mac)
        Assert.That(Lock.portableSources masks '/' isGen mac, Is.EqualTo mac)
        // the identity where msbuild spells with `/`, whatever the list
        Assert.That(Lock.portableSources masks '/' isGen windows, Is.EqualTo windows)
        // and so the same `Placed`: the explicit file and the generated one only
        let placed = Lock.placedSources masks isGen (Lock.portableSources masks '\\' isGen windows)
        Assert.That(placed, Is.EqualTo (Lock.placedSources masks isGen mac))
        Assert.That(placed, Is.EqualTo [ "/r/proj/zz/Z.cs", ""; gen, "/r/shared/Link.cs" ])
        Assert.That((Lock.placedSources masks isGen windows).Length, Is.EqualTo 4)

    [<Test>]
    member x.``item switch values msbuild globbed on Windows are recorded in the order of macOS``() =
        let item (o: string) =
            match o.IndexOf ':' with
            | -1 -> None
            | i when o.StartsWith "/resource:" || o.StartsWith "/additionalfile:" -> Some (o.Substring (1, i - 1), o.Substring(i + 1).Split(',').[0])
            | _ -> None
        let options (resources: string list) (additional: string list) =
            [ "/noconfig"; "/debug:portable" ]
            @ (resources |> List.map (fun r -> sprintf "/resource:/r/p/%s,X.%s" r (r.Replace ('/', '.'))))
            @ [ "/target:exe"; "/analyzerconfig:/r/p/.editorconfig"; "/analyzerconfig:/r/p/Abc/.editorconfig" ]
            @ (additional |> List.map (sprintf "/additionalfile:/r/p/%s"))
            @ [ "/warnaserror+:NU1605" ]
        let mac = options [ "Data/a.txt"; "Data/Sub/b.txt"; "DataX/c.txt"; "Data_1.txt" ] [ "Data/a.txt"; "Data/Sub/b.txt"; "DataX/c.txt" ]
        let windows = options [ "DataX/c.txt"; "Data/a.txt"; "Data/Sub/b.txt"; "Data_1.txt" ] [ "DataX/c.txt"; "Data/a.txt"; "Data/Sub/b.txt" ]
        Assert.That(Lock.portableItemSwitches '\\' item windows, Is.EqualTo mac)
        Assert.That(Lock.portableItemSwitches '/' item windows, Is.EqualTo windows)
        Assert.That(Lock.portableItemSwitches '/' item mac, Is.EqualTo mac)
        // a hand-written block out of the native order keeps it; the other options keep theirs
        let explicit = options [ "Zeta.txt"; "Alpha.txt" ] []
        Assert.That(Lock.portableItemSwitches '\\' item explicit, Is.EqualTo explicit)

    [<Test>]
    member x.``with masks, a lock writes only the sources the masks do not put in place, and a build puts them back``() =
        let masks = [ "/r/proj/**/*.cs"; "/r/shared/Link.cs"; "!/r/proj/obj/**/*" ]
        let gen = "/r/proj/obj/xake/App.AssemblyInfo.cs"
        // msbuild's order: the masks' (per mask, ordinal ignoring case) but Z.cs, compiled first,
        // and the generated file last
        let sources = [ "/r/proj/Z.cs"; "/r/proj/a.cs"; "/r/proj/B.cs"; "/r/proj/sub/C.cs"; "/r/shared/Link.cs"; gen ]
        Assert.That(Lock.canonicalSources masks (List.take 5 sources),
                    Is.EqualTo [ "/r/proj/a.cs"; "/r/proj/B.cs"; "/r/proj/sub/C.cs"; "/r/proj/Z.cs"; "/r/shared/Link.cs" ])
        let placed = Lock.placedSources masks ((=) gen) sources
        Assert.That(placed, Is.EqualTo [ "/r/proj/Z.cs", ""; gen, "/r/shared/Link.cs" ])
        let files = List.take 5 sources |> List.sort
        Assert.That(Lock.reconstructSources masks placed (fun _ -> true) files, Is.EqualTo sources)
        // a file added since takes its place in the masks' order; a deleted one is left out
        let now = files |> List.filter ((<>) "/r/proj/B.cs") |> List.append [ "/r/proj/b2.cs" ]
        Assert.That(Lock.reconstructSources masks placed (fun f -> f = gen || List.contains f now) now,
                    Is.EqualTo [ "/r/proj/Z.cs"; "/r/proj/a.cs"; "/r/proj/b2.cs"; "/r/proj/sub/C.cs"; "/r/shared/Link.cs"; gen ])
        // written and read back: the same text, the placed files only in Sources
        let c = { Csc.ofArgs ([ "/noconfig" ] @ sources) with Name = "App"; Framework = "net8.0"; Directory = "/r/proj"; Generated = [ gen, "// g" ] }
        let c = { c with Dependencies = { c.Dependencies with Compiler = { Tool = "csc"; Path = "/r/dotnet/sdk/8.0.425/Roslyn/bincore/csc.dll"; Sha256 = ""; Version = "" } } }
        let entry =
            { Lock.ofCsc c with
                Evaluation = { Lock.Evaluation.Empty with Project = "/r/proj/App.csproj"; Sdk = "8.0.425" }
                Recorded = Some { Projects = []; Masks = masks; Placed = None; App = None; Markup = []; Satellites = None } }
        let rootsHere = [ "$(ProjectRoot)", "/r/proj"; "$(Shared)", "/r/shared"; "$(DotnetRoot)", "/r/dotnet"; "$(NuGetPackageRoot)", "/r/pkgs" ]
        let text = Lock.format rootsHere { Configuration = "Release"; Properties = []; Entries = [ entry ] }
        Assert.That(text, Does.Contain "\"Sources\": [\n          \"$(ProjectRoot)/Z.cs\",\n          \"$(ProjectRoot)/obj/xake/App.AssemblyInfo.cs\"\n        ]")
        Assert.That(text, Does.Contain "\"Placed\": {\n          \"$(ProjectRoot)/Z.cs\": \"\",\n          \"$(ProjectRoot)/obj/xake/App.AssemblyInfo.cs\": \"$(Shared)/Link.cs\"\n        }")
        let back = Lock.parse rootsHere text
        Assert.That(back.Entries.Head.Recorded.Value.Placed, Is.EqualTo (Some placed))
        Assert.That(Lock.format rootsHere back, Is.EqualTo text)

    [<Test>]
    member x.``document properties are tokenized like paths``() =
        let text = Lock.format roots { Configuration = "Release"; Properties = [ "Brand", "X"; "RestoreConfigFile", "/r/proj/NuGet.config" ]; Entries = [] }
        Assert.That(text, Does.Contain "\"RestoreConfigFile\": \"$(ProjectRoot)/NuGet.config\"")
        Assert.That(text, Does.Contain "\"Brand\": \"X\"")
        Assert.That((Lock.parse roots text).Properties, Is.EqualTo [ "Brand", "X"; "RestoreConfigFile", "/r/proj/NuGet.config" ])

    [<Test>]
    member x.``msbuild's quotes are taken off a path, but not off a path list item with a comma``() =
        Assert.That(Import.unquote "/analyzerconfig:\"/a/~b/x.editorconfig\"", Is.EqualTo "/analyzerconfig:/a/~b/x.editorconfig")
        Assert.That(Import.unquote "\"/a b/c.cs\"", Is.EqualTo "/a b/c.cs")
        Assert.That(Import.unquote "/reference:\"/a,b.dll\",alias", Is.EqualTo "/reference:\"/a,b.dll\",alias")
        Assert.That(Import.unquote "/reference:\"/a~/b.dll\",alias", Is.EqualTo "/reference:/a~/b.dll,alias")
        Assert.That(Import.unquote "/define:\"A;B\"", Is.EqualTo "/define:A;B")
        Assert.That(Import.unquote "/nowarn:1591", Is.EqualTo "/nowarn:1591")
        // a path with a space, unquoted, is quoted again in the response file the runner writes
        let c = Csc.ofArgs [ Import.unquote "\"/a b/c.cs\"" ]
        Assert.That(c.Sources, Is.EqualTo [ "/a b/c.cs" ])

    [<Test>]
    member x.``a recorded file outside every root and package folder is refused, naming it``() =
        let entry = x.Recorded [ "/opt/elsewhere/X.dll" ]
        let e = Assert.Throws<exn>(fun () -> Lock.format roots { Configuration = "Release"; Properties = []; Entries = [ entry ] } |> ignore)
        Assert.That(e.Message, Does.Contain "/opt/elsewhere/X.dll")
        Assert.That(e.Message, Does.Contain "cannot be named portably")

    [<Test>]
    member x.``a format 1 lock of an imported project is refused; a composed one still reads``() =
        let entry name project =
            sprintf """{ "Name": "%s", "Framework": "net8.0",
      "Evaluation": { "Project": "%s", "ProjectRefs": [], "Imports": [], "Sdk": "", "SdkPin": "", "Properties": {} },
      "Compilation": { "Directory": "/r/proj", "Options": [], "Defines": [], "Sources": [], "Generated": {}, "Resources": {} },
      "Dependencies": { "Compiler": { "Tool": "csc", "Path": "", "Sha256": "", "Version": "" }, "References": [], "Analyzers": [], "Packages": [] } }""" name project
        let lockOf (e: string) = sprintf """{ "Configuration": "Release", "Properties": {}, "Entries": [ %s ] }""" e
        let e = Assert.Throws<exn>(fun () -> Lock.parse roots (lockOf (entry "App" "$(ProjectRoot)/App.csproj")) |> ignore)
        Assert.That(e.Message, Does.Contain "lock format 1 is older than 2")
        Assert.That(e.Message, Does.Contain "run the import again")
        Assert.That((Lock.parse roots (lockOf (entry "Composed" ""))).Entries.Head.Name, Is.EqualTo "Composed")
        Assert.That(e.Message, Does.Contain "Xake's own resolution of the project, not msbuild's")
        let newer = Assert.Throws<exn>(fun () -> Lock.parse roots """{ "Format": 3, "Configuration": "", "Properties": {}, "Entries": [] }""" |> ignore)
        Assert.That(newer.Message, Does.Contain "newer")
        // what Project.import writes is marked: format 1, legacy, read as before
        let legacy = sprintf """{ "Format": 1, "Legacy": "Project.import", "Configuration": "Release", "Properties": {}, "Entries": [ %s ] }""" (entry "App" "$(ProjectRoot)/App.csproj")
        let doc = Lock.parse roots legacy
        Assert.That(doc.Entries.Head.Name, Is.EqualTo "App")
        Assert.That(Lock.format roots doc, Does.StartWith "{\n  \"Format\": 1,\n  \"Legacy\": \"Project.import\",\n")
        // and a format-2 lock never holds such an entry
        let unrecorded = Assert.Throws<exn>(fun () -> Lock.parse roots (sprintf """{ "Format": 2, "Configuration": "Release", "Properties": {}, "Entries": [ %s ] }""" (entry "App" "$(ProjectRoot)/App.csproj")) |> ignore)
        Assert.That(unrecorded.Message, Does.Contain "msbuild did not record")

    [<Test>]
    member x.``host strings: a root, the home folder or a runtime identifier left in a lock text``() =
        let home = (Environment.GetFolderPath Environment.SpecialFolder.UserProfile).Replace ('\\', '/')
        Assert.That(Import.hostStrings roots [] "\"$(ProjectRoot)/a.cs\",\n\"pkg:x/1.0/lib/x.dll\"", Is.Empty)
        Assert.That(Import.hostStrings roots [] "\"/r/proj/a.cs\"", Is.EqualTo [ "\"/r/proj/a.cs\"" ])
        Assert.That(Import.hostStrings roots [] (sprintf "\"%s/.nuget/x.dll\"" home), Has.Length.EqualTo 1)
        Assert.That(Import.hostStrings roots [] "\"pack:Microsoft.NETCore.App.Host.osx-arm64/8.0.11/x\"", Is.Empty)
        Assert.That(Import.hostStrings roots [] "\"$(DotnetRoot)/packs/Host/8.0.11/runtimes/osx-arm64/native/apphost\"", Has.Length.EqualTo 1)

    [<Test>]
    member x.``host strings: a Windows path in a lock string, every backslash doubled``() =
        let roots = [ "$(Root)", "C:/root"; "$(Share)", "//srv/share/root" ]
        Assert.That(Import.hostStrings roots [] """ "build_property.ProjectDir = C:\\root\\repo\\src\\P\\\n" """, Has.Length.EqualTo 1)
        Assert.That(Import.hostStrings roots [] """ "x = \\\\srv\\share\\root\\repo\\" """, Has.Length.EqualTo 1)
        Assert.That(Import.hostStrings roots [] """ "build_property.ProjectDir = $(Root)/repo/src/P/\n" """, Is.Empty)
        Assert.That(Import.hostStrings roots [] """ "x = D:\\other\\repo" """, Is.Empty)

    [<Test>]
    member x.``analyzer config: a Windows path under a root is written with / and tokenized``() =
        let roots = [ "$(Root)", "C:/root"; "$(Share)", "//srv/share/root" ]
        let paths = Import.analyzerConfigPaths (List.map snd roots)
        let config =
            String.concat "\n"
                [ "is_global = true"
                  @"build_property.ProjectDir = C:\root\repo\src\P\"
                  @"build_property.Unc = \\srv\share\root\repo\"
                  @"build_property.Root = C:\root"
                  @"build_property.Other = D:\m\n"
                  @"build_property.Longer = C:\rootx\y"
                  "build_property.RootNamespace = P"
                  "[C:/root/repo/src/P/C.cs]"
                  @"build_metadata.Compile.M = C:\root\repo\m.txt" ]
        let written = paths "P.GeneratedMSBuildEditorConfig.editorconfig" config
        Assert.That(written.Split '\n', Is.EqualTo
                        [| "is_global = true"
                           "build_property.ProjectDir = C:/root/repo/src/P/"
                           "build_property.Unc = //srv/share/root/repo/"
                           "build_property.Root = C:/root"
                           @"build_property.Other = D:\m\n"
                           @"build_property.Longer = C:\rootx\y"
                           "build_property.RootNamespace = P"
                           "[C:/root/repo/src/P/C.cs]"
                           "build_metadata.Compile.M = C:/root/repo/m.txt" |])
        // what the lock then holds (`Lock.format` tokenizes `Generated` so), and expands back to
        let tokenized = Roots.tokenizeText roots written
        Assert.That(tokenized, Does.Contain "build_property.ProjectDir = $(Root)/repo/src/P/\n")
        Assert.That(tokenized, Does.Contain "build_property.Unc = $(Share)/repo/\n")
        Assert.That(Roots.expand roots "$(Share)/repo/", Is.EqualTo "//srv/share/root/repo/")
        // a .globalconfig too; any other file, and a config without a backslash, as it is
        Assert.That(paths "x.globalconfig" @"a = C:\root\b", Is.EqualTo "a = C:/root/b")
        Assert.That(paths "AssemblyInfo.cs" @"a = C:\root\b", Is.EqualTo @"a = C:\root\b")
        Assert.That(paths "x.editorconfig" "a = /r/b\n", Is.EqualTo "a = /r/b\n")


/// `Import.record` end to end on a two-project solution: a library (netstandard2.0 and net8.0,
/// a package) and an application (net472 and net8.0, an exe, a project reference, a resx, a
/// named resource, implicit usings). The locks hold no string of this machine; Xake builds
/// them into the same files as `dotnet build`, with the same types and methods; importing
/// again -- after Xake's build and after `dotnet build` -- writes the same locks (no facade or
/// reference depends on what is already built).
[<TestFixture>]
type ``Import record``() =
    inherit XakeTestBase("import-record")

    let runDotnet (workDir: string) (args: string list) =
        let psi = ProcessStartInfo ("dotnet")
        // no msbuild node left holding the redirected output (ReadToEnd would wait for it)
        psi.Environment.["MSBUILDDISABLENODEREUSE"] <- "1"
        // the msbuild of the SDK `global.json` picks there, not the test host's (`dotnet test`
        // on SDK 11 under a fixture pinned to SDK 10: SDK 11's MSBuild, a reused node, a hang)
        for n in [ "MSBuildSDKsPath"; "MSBuildExtensionsPath"; "MSBUILD_EXE_PATH"; "MSBuildLoadMicrosoftTargetsReadOnly" ] do
            psi.Environment.Remove n |> ignore
        psi.WorkingDirectory <- workDir
        psi.RedirectStandardOutput <- true
        psi.RedirectStandardError <- true
        psi.UseShellExecute <- false
        for a in args do psi.ArgumentList.Add a
        use p = Process.Start psi
        let out = p.StandardOutput.ReadToEnd ()
        let err = p.StandardError.ReadToEnd ()
        p.WaitForExit ()
        if p.ExitCode <> 0 then
            failwithf "'dotnet %s' failed (exit %d):\n%s\n%s" (String.Join (" ", args)) p.ExitCode out err

    /// (types, methods, manifest resources) of an assembly.
    let metadata (path: string) =
        use stream = File.OpenRead path
        use pe = new System.Reflection.PortableExecutable.PEReader (stream)
        let md = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader pe
        md.TypeDefinitions.Count, md.MethodDefinitions.Count,
        [ for h in md.ManifestResources -> md.GetString (md.GetManifestResource h).Name ] |> List.sort

    let resx (entries: (string * string) list) =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<root>\n"
        + "  <resheader name=\"resmimetype\"><value>text/microsoft-resx</value></resheader>\n"
        + "  <resheader name=\"version\"><value>2.0</value></resheader>\n"
        + (entries |> List.map (fun (k, v) -> sprintf "  <data name=\"%s\" xml:space=\"preserve\"><value>%s</value></data>\n" k v) |> String.concat "")
        + "</root>\n"

    let projects = [ "lib/lib.csproj"; "app/app.csproj" ]
    let lockOf name cfg = sprintf "locks/%s/%s.json" name cfg
    let outOf cfg fwk name = sprintf "out/%s/%s/%s" cfg fwk name

    let fixture () =
        for d in [ "lib"; "app"; "out"; "locks"; "obj" ] do if Directory.Exists d then Directory.Delete (d, true)
        for d in [ "lib"; "app/Data" ] do Directory.CreateDirectory d |> ignore
        let libProject = """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFrameworks>netstandard2.0;net8.0</TargetFrameworks><GenerateDocumentationFile>true</GenerateDocumentationFile><NoWarn>$(NoWarn);1591</NoWarn></PropertyGroup>
  <ItemGroup><PackageReference Include="Newtonsoft.Json" Version="13.0.3" /></ItemGroup>
</Project>
"""
        File.WriteAllText ("lib/lib.csproj", libProject)
        File.WriteAllText ("lib/C.cs", "namespace Lib { public class C { public static string S() => Newtonsoft.Json.JsonConvert.SerializeObject (new [] { 1, 2 }); } }\n")
        let appProject = """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFrameworks>net472;net8.0</TargetFrameworks><OutputType>Exe</OutputType><LangVersion>latest</LangVersion><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
  <ItemGroup><ProjectReference Include="../lib/lib.csproj" /><EmbeddedResource Include="Data/t.txt" LogicalName="X.txt" /></ItemGroup>
</Project>
"""
        File.WriteAllText ("app/app.csproj", appProject)
        File.WriteAllText ("app/P.cs", "class P { static void Main() { Console.WriteLine(Lib.C.S() + new System.Resources.ResourceManager(\"app.R\", typeof(P).Assembly).GetString(\"A\")); } }\n")
        File.WriteAllText ("app/R.resx", resx [ "A", "a" ])
        File.WriteAllText ("app/Data/t.txt", "t\n")

    member private x.Run (label: string) (rules': Rule<ExecContext> list) (targets: string list) =
        xake {x.TestOptions with FileLog = label + ".log"; ThrowOnError = true; ScriptVars = [ "CI", "off"; "CSC_SERVER", "off" ]; FileLogLevel = Loud} {
            want targets
            rules rules'
        }

    member private x.Import (label: string) =
        let result = ref []
        x.Run label [ label => recipe {
                          do! alwaysRerun ()
                          let! i = Import.record { Import.RecordOptions.Default with LockOf = lockOf; OutOf = outOf } projects
                          result.Value <- i } ] [ label ]
        result.Value

    member private x.Build (label: string) =
        let compile = recipe {
            let! m = matched
            let cfg = m["cfg"]
            let fwk = m["fwk"]
            let name = m["name"]
            do! Locks.compileAs (lockOf name cfg) fwk [] }
        let doc = recipe {
            let! m = matched
            let cfg = m["cfg"]
            let fwk = m["fwk"]
            let name = m["name"]
            do! Locks.doc Locks.Settings.Default (lockOf name cfg) fwk }
        x.Run label
            [ command "build" { do! Locks.needAll (!! "*/xake.project.json") "Release" lockOf outOf }
              "out/(cfg:*)/(fwk:*)/(name:*)/*.dll" ..> compile
              "out/(cfg:*)/(fwk:*)/(name:*)/*.exe" ..> compile
              "out/(cfg:*)/(fwk:*)/(name:*)/*.xml" ..> doc ]
            [ "build" ]

    member private x.Locks () = [ for p in [ "lib"; "app" ] -> File.ReadAllText (lockOf p "Release") ]

    [<Test>]
    member x.``a two-project solution records, builds as dotnet build does, and records the same again``() =
        fixture ()
        let imported = x.Import "import-1"
        Assert.That(imported |> List.collect (fun i -> i.Locks), Is.EqualTo [ lockOf "lib" "Release"; lockOf "app" "Release" ])
        let locks = x.Locks ()
        let here = (Directory.GetCurrentDirectory ()).Replace ('\\', '/')
        let home = (Environment.GetFolderPath Environment.SpecialFolder.UserProfile).Replace ('\\', '/')
        for text in locks do
            Assert.That(text, Does.Not.Contain here)
            Assert.That(text, Does.Not.Contain home)
            Assert.That(text, Does.Not.Contain "\r")
            Assert.That(text, Does.StartWith "{\n  \"Format\": 2,")
        let app = locks.[1]
        Assert.That(app, Does.Contain "\"Id\": \"project:lib\"")
        Assert.That(app, Does.Contain "\"Id\": \"pkg:newtonsoft.json/13.0.3/lib/")
        Assert.That(app, Does.Contain "\"Id\": \"pkg:microsoft.netframework.referenceassemblies.net472/")
        Assert.That(app, Does.Contain "\"Id\": \"sdk:Roslyn/bincore/csc.dll\"")
        Assert.That(app, Does.Contain "\"By\": \"msbuild\"")
        Assert.That(app, Does.Contain "/nullable:enable")
        Assert.That(app, Does.Contain "/resource:$(ProjectRoot)/obj/xake/app/net8.0/Release/app.R.resources")
        Assert.That(app, Does.Contain "/resource:$(ProjectRoot)/app/Data/t.txt,X.txt")
        Assert.That(app, Does.Contain "app.GlobalUsings.g.cs")
        Assert.That(app, Does.Contain "\"TargetFileName\": \"app.exe\"")
        // the targeting pack is a package row too (the SBOM's component)
        Assert.That(app, Does.Contain "{ \"Id\": \"microsoft.netcore.app.ref\", \"Version\": \"8.0.")
        Assert.That(app, Does.Not.Contain "/out:")
        Assert.That(app, Does.Not.Contain "/refout:")

        // Xake builds every framework of both projects from the locks
        x.Build "build-1"
        let produced =
            [ "out/Release/netstandard2.0/lib/lib.dll"; "out/Release/net8.0/lib/lib.dll"
              "out/Release/net472/app/app.exe"; "out/Release/net8.0/app/app.dll" ]
        for f in produced do Assert.That(File.Exists f, f)
        Assert.That(File.Exists "out/Release/net8.0/lib/lib.xml")

        // the application's output is `app.exe` (msbuild's `TargetFileName`): asked as `app.dll` is not it
        let compile = recipe {
            let! m = matched
            let cfg = m["cfg"]
            let fwk = m["fwk"]
            let name = m["name"]
            do! Locks.compileAs (lockOf name cfg) fwk [] }
        let asDll = Assert.Throws<XakeException>(fun () ->
            x.Run "build-asdll" [ "out/(cfg:*)/(fwk:*)/(name:*)/*.dll" ..> compile ] [ "out/Release/net472/app/app.dll" ])
        Assert.That(asDll.Data0, Does.Contain "is not the output of the lock")
        Assert.That(asDll.Data0, Does.Contain "(app.exe)")
        Assert.That(File.Exists "out/Release/net472/app/app.dll", Is.False)

        // the same again: after Xake's build nothing changes
        let again = x.Import "import-2"
        Assert.That(again |> List.exists (fun i -> i.Written), Is.False)
        Assert.That(x.Locks (), Is.EqualTo locks)

        // msbuild's own build: the same compile outputs, the same types, methods and resources
        let here = Directory.GetCurrentDirectory ()
        runDotnet (here </> "app") [ "build"; "app.csproj"; "-c"; "Release"; "-p:NuGetAudit=false" ]
        let msbuildOf =
            [ "out/Release/netstandard2.0/lib/lib.dll", "lib/bin/Release/netstandard2.0/lib.dll"
              "out/Release/net8.0/lib/lib.dll", "lib/bin/Release/net8.0/lib.dll"
              "out/Release/net472/app/app.exe", "app/bin/Release/net472/app.exe"
              "out/Release/net8.0/app/app.dll", "app/bin/Release/net8.0/app.dll" ]
        for ours, theirs in msbuildOf do
            Assert.That(File.Exists theirs, theirs)
            Assert.That(metadata ours, Is.EqualTo (metadata theirs), ours)
            Assert.That(File.Exists (Path.ChangeExtension (ours, ".pdb")), Is.EqualTo (File.Exists (Path.ChangeExtension (theirs, ".pdb"))), ours)
        let _, _, resources = metadata "out/Release/net8.0/app/app.dll"
        Assert.That(resources, Is.EqualTo [ "X.txt"; "app.R.resources" ])

        // and after msbuild's build (bin/ and obj/ full of outputs): still the same locks
        let third = x.Import "import-3"
        Assert.That(third |> List.exists (fun i -> i.Written), Is.False)
        Assert.That(x.Locks (), Is.EqualTo locks)

        // the lock keeps the description's masks and only the sources they do not put in place
        // (the generated ones): a source added since is compiled without a new import
        Assert.That(app, Does.Contain "\"Masks\": [")
        Assert.That(app, Does.Contain "\"Placed\": {")
        // P.cs only as what the first generated source follows, once per framework
        Assert.That(app.Split("\"$(ProjectRoot)/app/P.cs\"").Length - 1, Is.EqualTo 2)
        Assert.That(app, Does.Contain "\"$(ProjectRoot)/obj/xake/app/net8.0/Release/app.GlobalUsings.g.cs\": \"$(ProjectRoot)/app/P.cs\"")
        let types, _, _ = metadata "out/Release/net8.0/app/app.dll"
        File.WriteAllText ("app/Extra.cs", "public class Extra { }\n")
        x.Build "build-2"
        let typesAfter, _, _ = metadata "out/Release/net8.0/app/app.dll"
        Assert.That(typesAfter, Is.EqualTo (types + 1))
        Assert.That(x.Locks (), Is.EqualTo locks)


/// What the `Import.record` end-to-end fixtures share: running dotnet, reading an assembly's
/// metadata, a resx text, and an import or a build in a Xake run of the fixture's folder.
module internal RecordKit =

    let runDotnet (workDir: string) (args: string list) =
        let psi = ProcessStartInfo ("dotnet")
        // no msbuild node left holding the redirected output (ReadToEnd would wait for it)
        psi.Environment.["MSBUILDDISABLENODEREUSE"] <- "1"
        // the msbuild of the SDK `global.json` picks there, not the test host's (`dotnet test`
        // on SDK 11 under a fixture pinned to SDK 10: SDK 11's MSBuild, a reused node, a hang)
        for n in [ "MSBuildSDKsPath"; "MSBuildExtensionsPath"; "MSBUILD_EXE_PATH"; "MSBuildLoadMicrosoftTargetsReadOnly" ] do
            psi.Environment.Remove n |> ignore
        psi.WorkingDirectory <- workDir
        psi.RedirectStandardOutput <- true
        psi.RedirectStandardError <- true
        psi.UseShellExecute <- false
        for a in args do psi.ArgumentList.Add a
        use p = Process.Start psi
        let out = p.StandardOutput.ReadToEnd ()
        let err = p.StandardError.ReadToEnd ()
        p.WaitForExit ()
        if p.ExitCode <> 0 then
            failwithf "'dotnet %s' failed (exit %d):\n%s\n%s" (String.Join (" ", args)) p.ExitCode out err

    /// (types, methods, manifest resources) of an assembly.
    let metadata (path: string) =
        use stream = File.OpenRead path
        use pe = new System.Reflection.PortableExecutable.PEReader (stream)
        let md = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader pe
        md.TypeDefinitions.Count, md.MethodDefinitions.Count,
        [ for h in md.ManifestResources -> md.GetString (md.GetManifestResource h).Name ] |> List.sort

    let resx (entries: (string * string) list) =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<root>\n"
        + "  <resheader name=\"resmimetype\"><value>text/microsoft-resx</value></resheader>\n"
        + "  <resheader name=\"version\"><value>2.0</value></resheader>\n"
        + (entries |> List.map (fun (k, v) -> sprintf "  <data name=\"%s\" xml:space=\"preserve\"><value>%s</value></data>\n" k v) |> String.concat "")
        + "</root>\n"

    let lockOf name cfg = sprintf "locks/%s/%s.json" name cfg
    let outOf cfg fwk name = sprintf "out/%s/%s/%s" cfg fwk name

    /// Deletes the folders and writes the files (path, text) of a fixture.
    let write (folders: string list) (files: (string * string) list) =
        for d in folders do if Directory.Exists d then Directory.Delete (d, true)
        for path, text in files do
            match Path.GetDirectoryName path with "" -> () | dir -> Directory.CreateDirectory dir |> ignore
            File.WriteAllText (path, text)

    let run (options: ExecOptions) (label: string) (rules': Rule<ExecContext> list) (targets: string list) =
        // the defaults for the names the caller's options do not set: a name is defined once
        let defaults = [ "CI", "off"; "CSC_SERVER", "off" ] |> List.filter (fun (name, _) -> not (List.exists (fst >> (=) name) options.ScriptVars))
        xake {options with FileLog = label + ".log"; ThrowOnError = true; ScriptVars = options.ScriptVars @ defaults; FileLogLevel = Loud} {
            want targets
            rules rules'
        }

    /// `Import.record` of `projects` with `options` (the fixture's lock and output layout by
    /// default), in a run of its own.
    let import (options: ExecOptions) (label: string) (record: Import.RecordOptions) (projects: string list) =
        let result = ref []
        run options label [ label => recipe {
                                do! alwaysRerun ()
                                let! i = Import.record record projects
                                result.Value <- i } ] [ label ]
        result.Value

    let recordDefault = { Import.RecordOptions.Default with LockOf = lockOf; OutOf = outOf }

    /// The fixture's outputs of configuration `cfg`, built from the locks with `settings`.
    let buildWith (options: ExecOptions) (label: string) (cfg: string) (settings: Locks.Settings) =
        let compile = recipe {
            let! m = matched
            let cfg = m["cfg"]
            let fwk = m["fwk"]
            let name = m["name"]
            do! Locks.compile settings (lockOf name cfg) fwk }
        let doc = recipe {
            let! m = matched
            let cfg = m["cfg"]
            let fwk = m["fwk"]
            let name = m["name"]
            do! Locks.doc settings (lockOf name cfg) fwk }
        run options label
            [ command "build" { do! Locks.needAll (!! "*/xake.project.json") cfg lockOf outOf }
              "out/(cfg:*)/(fwk:*)/(name:*)/*.dll" ..> compile
              "out/(cfg:*)/(fwk:*)/(name:*)/*.exe" ..> compile
              "out/(cfg:*)/(fwk:*)/(name:*)/*.xml" ..> doc ]
            [ "build" ]

    /// The fixture's outputs of configuration `cfg`, built from the locks.
    let build (options: ExecOptions) (label: string) (cfg: string) =
        buildWith options label cfg Locks.Settings.Default

    /// The run folders (`run/<cfg>/<fwk>/<name>/`, `Locks.runFolderWith` by `mode`) of every
    /// application and test project of configuration `cfg`, over the fixture's per-project
    /// outputs (the compile rules of `build`).
    let deploy (options: ExecOptions) (label: string) (cfg: string) (mode: RunFolder.Mode) =
        let compile = recipe {
            let! m = matched
            let cfg = m["cfg"]
            let fwk = m["fwk"]
            let name = m["name"]
            do! Locks.compileAs (lockOf name cfg) fwk [] }
        let doc = recipe {
            let! m = matched
            let cfg = m["cfg"]
            let fwk = m["fwk"]
            let name = m["name"]
            do! Locks.doc Locks.Settings.Default (lockOf name cfg) fwk }
        run options label
            [ command "deploy" {
                let! folders = Locks.runFoldersWith [] (!! "*/xake.project.json") cfg lockOf Locks.runOf
                do! need folders }
              "run/(cfg:*)/(fwk:*)/(name:*)/.xake-run.txt" ..> recipe {
                let! m = matched
                let cfg = m["cfg"]
                let fwk = m["fwk"]
                let name = m["name"]
                do! Locks.runFolderWith [] mode lockOf outOf cfg fwk name }
              "out/(cfg:*)/(fwk:*)/(name:*)/*.dll" ..> compile
              "out/(cfg:*)/(fwk:*)/(name:*)/*.exe" ..> compile
              "out/(cfg:*)/(fwk:*)/(name:*)/*.xml" ..> doc ]
            [ "deploy" ]

    let sdkProject (properties: string) (items: string) =
        sprintf "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>%s</PropertyGroup>\n  <ItemGroup>%s</ItemGroup>\n</Project>\n" properties items


/// `Import.record` over several configurations and a platform: the restore solution declares
/// every configuration|platform asked for, and each configuration is restored for itself (a
/// package may depend on it).
[<TestFixture>]
type ``Import record configurations``() =
    inherit XakeTestBase("import-record-cfg")

    let fixture () =
        RecordKit.write [ "one"; "out"; "locks"; "obj" ]
            [ "one/one.csproj",
                RecordKit.sdkProject "<TargetFramework>net8.0</TargetFramework>"
                    "<PackageReference Include=\"Newtonsoft.Json\" Version=\"13.0.3\" Condition=\"'$(Configuration)' == 'Debug'\" />"
              "one/C.cs",
                "namespace One { public class C {\n#if DEBUG\n  public static string S() => Newtonsoft.Json.JsonConvert.SerializeObject (1);\n#else\n  public static string S() => \"1\";\n#endif\n} }\n" ]

    [<Test>]
    member x.``Debug and Release are recorded, each with its own restore, and both build``() =
        fixture ()
        let imported =
            RecordKit.import x.TestOptions "import-cfg" { RecordKit.recordDefault with Configurations = [ "Debug"; "Release" ] } [ "one/one.csproj" ]
        Assert.That(imported |> List.collect (fun i -> i.Locks), Is.EqualTo [ RecordKit.lockOf "one" "Debug"; RecordKit.lockOf "one" "Release" ])
        let debug, release = File.ReadAllText (RecordKit.lockOf "one" "Debug"), File.ReadAllText (RecordKit.lockOf "one" "Release")
        Assert.That(debug, Does.Contain "\"DEBUG\"")
        Assert.That(release, Does.Not.Contain "\"DEBUG\"")
        // the package of the Debug configuration only
        Assert.That(debug, Does.Contain "pkg:newtonsoft.json/13.0.3/")
        Assert.That(release, Does.Not.Contain "newtonsoft")
        RecordKit.build x.TestOptions "build-debug" "Debug"
        RecordKit.build x.TestOptions "build-release" "Release"
        Assert.That(File.Exists "out/Debug/net8.0/one/one.dll")
        Assert.That(File.Exists "out/Release/net8.0/one/one.dll")

    [<Test>]
    member x.``a Platform property is a platform of the restore solution``() =
        fixture ()
        RecordKit.import x.TestOptions "import-x64" { RecordKit.recordDefault with Properties = [ "Platform", "x64" ] } [ "one/one.csproj" ] |> ignore
        let release = File.ReadAllText (RecordKit.lockOf "one" "Release")
        Assert.That(release, Does.Contain "/platform:x64")
        Assert.That(release, Does.Contain "\"Platform\": \"x64\"")


/// Two imports of one project at once, with different properties (two brands): each records
/// its own AssemblyInfo, since each design-time build writes into an intermediate folder of
/// its own.
[<TestFixture>]
type ``Import record concurrent brands``() =
    inherit XakeTestBase("import-record-brands")

    [<Test>]
    member x.``two brands imported at once record their own generated texts``() =
        RecordKit.write [ "b"; "out"; "locks"; "obj"; "desc" ]
            [ "b/b.csproj", RecordKit.sdkProject "<TargetFramework>net8.0</TargetFramework><AssemblyTitle>Brand-$(Brand)</AssemblyTitle>" ""
              "b/C.cs", "namespace B { public class C { } }\n" ]
        let options brand =
            { RecordKit.recordDefault with
                Properties = [ "Brand", brand ]
                DescriptionOf = (fun _ -> sprintf "desc/%s/xake.project.json" brand)
                LockOf = (fun name cfg -> sprintf "locks/%s/%s/%s.json" brand name cfg) }
        let importOf brand = sprintf "import-%s" brand => recipe {
                                 do! alwaysRerun ()
                                 let! _ = Import.record (options brand) [ "b/b.csproj" ]
                                 () }
        let brands = [ "Acme"; "Globex"; "Third" ]
        // one `need` of all: the targets of a command line run one after the other
        let all = "import-all" => recipe { do! need (brands |> List.map (sprintf "import-%s")) }
        RecordKit.run { x.TestOptions with Threads = 4 } "import-brands" (all :: (brands |> List.map importOf)) [ "import-all" ]
        // nothing in msbuild's own intermediate folder, which an IDE or `dotnet build` writes too
        Assert.That(File.Exists "b/obj/Release/net8.0/b.AssemblyInfo.cs", Is.False)
        Assert.That(Directory.GetDirectories ("b/obj/xake-record"), Has.Length.EqualTo brands.Length)
        for brand in brands do
            let text = File.ReadAllText (sprintf "locks/%s/b/Release.json" brand)
            Assert.That(text, Does.Contain (sprintf "AssemblyTitleAttribute(\\\"Brand-%s\\\")" brand), brand)
            for other in brands do
                if other <> brand then Assert.That(text, Does.Not.Contain ("Brand-" + other), brand)

    /// The restore output too (`project.assets.json`, `nuget.g.props`/`.targets`): each import
    /// restores into its own `obj/xake-record/<key>/` (`MSBuildProjectExtensionsPath`), so a
    /// brand's lock never holds the packages of a brand restored at the same time.
    [<Test>]
    member x.``two brands imported at once record their own packages``() =
        let packages =
            "<PackageReference Include=\"Newtonsoft.Json\" Version=\"13.0.3\" Condition=\"'$(Brand)' == 'Acme'\" />"
            + "<PackageReference Include=\"NUnit\" Version=\"3.13.3\" Condition=\"'$(Brand)' == 'Globex'\" />"
        RecordKit.write [ "lib"; "app"; "out"; "locks"; "obj"; "desc" ]
            [ "lib/lib.csproj", RecordKit.sdkProject "<TargetFramework>net8.0</TargetFramework>" packages
              "lib/L.cs", "namespace L { public class C { } }\n"
              "app/app.csproj", RecordKit.sdkProject "<TargetFramework>net8.0</TargetFramework>" "<ProjectReference Include=\"../lib/lib.csproj\" />"
              "app/A.cs", "namespace A { public class C { } }\n" ]
        let options brand =
            { RecordKit.recordDefault with
                Properties = [ "Brand", brand ]
                DescriptionOf = (fun pf -> sprintf "desc/%s/%s/xake.project.json" brand (Path.GetFileNameWithoutExtension pf))
                LockOf = (fun name cfg -> sprintf "locks/%s/%s/%s.json" brand name cfg) }
        let importOf brand = sprintf "import-%s" brand => recipe {
                                 do! alwaysRerun ()
                                 let! _ = Import.record (options brand) [ "app/app.csproj"; "lib/lib.csproj" ]
                                 () }
        let brands = [ "Acme"; "Globex" ]
        // its own (NUnit brings NETStandard.Library for net8.0) and the other brand's packages
        let own = dict [ "Acme", [ "\"Newtonsoft.Json\"" ]; "Globex", [ "\"NUnit\""; "\"NETStandard.Library\"" ] ]
        let all = "import-all" => recipe { do! need (brands |> List.map (sprintf "import-%s")) }
        for round in 1 .. 3 do
            RecordKit.run { x.TestOptions with Threads = 4 } (sprintf "import-packages-%d" round) (all :: (brands |> List.map importOf)) [ "import-all" ]
            for brand in brands do
                for name in [ "lib"; "app" ] do
                    let text = File.ReadAllText (sprintf "locks/%s/%s/Release.json" brand name)
                    let what = sprintf "round %d, %s, %s" round brand name
                    for p in own.[brand] do Assert.That(text, Does.Contain p, what)
                    for other in brands do
                        if other <> brand then
                            for p in own.[other] do Assert.That(text, Does.Not.Contain p, what)
        // msbuild's own restore output is not written: an IDE or `dotnet build` keeps its own
        Assert.That(File.Exists "lib/obj/project.assets.json", Is.False)
        Assert.That(Directory.GetFiles ("lib/obj/xake-record", "project.assets.json", SearchOption.AllDirectories), Has.Length.EqualTo brands.Length)


/// `Import.record` against what a repository sets for itself: its own
/// `CustomAfterMicrosoftCommonTargets` (chained, not overridden), a shared resource outside
/// the project (its name from msbuild's `Link`), its `global.json` (the prerequisite's pin,
/// tokenized; a warning that the lock pins the SDK more strictly).
[<TestFixture>]
type ``Import record repository settings``() =
    inherit XakeTestBase("import-record-repo")

    let fixture () =
        RecordKit.write [ "app"; "shared"; "out"; "locks"; "obj" ]
            [ "Directory.Build.props",
                "<Project><PropertyGroup><CustomAfterMicrosoftCommonTargets>$(MSBuildThisFileDirectory)custom.targets</CustomAfterMicrosoftCommonTargets></PropertyGroup></Project>\n"
              "custom.targets", "<Project><PropertyGroup><DefineConstants>$(DefineConstants);CUSTOM_AFTER</DefineConstants></PropertyGroup></Project>\n"
              "global.json", "{ \"sdk\": { \"rollForward\": \"latestMajor\", \"version\": \"8.0.0\" } }\n"
              // a binary msbuild generates in its intermediate folder and hands the compiler (as
              // WPF does with g.resources): copied beside the lock byte for byte
              "app/app.csproj",
                RecordKit.sdkProject "<TargetFramework>net8.0</TargetFramework>" "<EmbeddedResource Include=\"../shared/Shared.resx\" />"
                |> fun t -> t.Replace ("</Project>", "  <Target Name=\"Blob\" BeforeTargets=\"CoreCompile\">\n    <Copy SourceFiles=\"blob.bin\" DestinationFiles=\"$(IntermediateOutputPath)app.g.resources\" />\n    <ItemGroup><_CoreCompileResourceInputs Include=\"$(IntermediateOutputPath)app.g.resources\" LogicalName=\"app.g.resources\" /></ItemGroup>\n  </Target>\n</Project>")
              "app/C.cs", "namespace App { public class C {\n#if CUSTOM_AFTER\n  public static int X = 1;\n#endif\n} }\n"
              "shared/Shared.resx", RecordKit.resx [ "A", "a" ] ]

    [<Test>]
    member x.``the repository's targets, a linked resource and the global.json pin are recorded``() =
        fixture ()
        let blob = Array.init 512 (fun i -> byte (i * 7 % 256)) |> Array.append "\r\n\xff\xfe"B
        File.WriteAllBytes ("app/blob.bin", blob)
        RecordKit.import x.TestOptions "import-repo" RecordKit.recordDefault [ "app/app.csproj" ] |> ignore
        let lock = File.ReadAllText (RecordKit.lockOf "app" "Release")
        // the repository's CustomAfterMicrosoftCommonTargets ran in the design-time build
        Assert.That(lock, Does.Contain "\"CUSTOM_AFTER\"")
        // a resource outside the project is named by its link (PrepareForBuild's AssignLinkMetadata)
        Assert.That(lock, Does.Contain "/obj/xake/app/net8.0/Release/app.Shared.resources\"")
        Assert.That(lock, Does.Contain "\"$(ProjectRoot)/shared/Shared.resx\"")
        // the prerequisite names the global.json by its tokenized path, and the import says the
        // lock pins the SDK more strictly than it
        Assert.That(lock, Does.Contain "\"Pin\": \"$(ProjectRoot)/global.json\"")
        let log = File.ReadAllText "import-repo.log"
        Assert.That(log, Does.Contain "pins the .NET SDK")
        RecordKit.build x.TestOptions "build-repo" "Release"
        let _, _, resources = RecordKit.metadata "out/Release/net8.0/app/app.dll"
        Assert.That(resources, Is.EqualTo [ "app.Shared.resources"; "app.g.resources" ])
        // the generated binary: beside the lock, named there, embedded unchanged
        Assert.That(lock, Does.Contain "\"/resource:$(ProjectRoot)/locks/app/Release.files/net8.0/app.g.resources,app.g.resources\"")
        Assert.That(File.ReadAllBytes "locks/app/Release.files/net8.0/app.g.resources", Is.EqualTo blob)
        let asm = Reflection.Assembly.Load (File.ReadAllBytes "out/Release/net8.0/app/app.dll")
        use stream = asm.GetManifestResourceStream "app.g.resources"
        use copy = new MemoryStream ()
        stream.CopyTo copy
        Assert.That(copy.ToArray (), Is.EqualTo blob)


/// `Import.record` of a project whose own target makes a binary resource from a menu source and
/// an image (an add-on's menu compiler, generic): the binary is copied beside the lock, and the
/// inputs the project declares (`XakeImportInput`, under `XakeImport`) go into `Evaluation.Imports`.
[<TestFixture>]
type ``Import record declared inputs``() =
    inherit XakeTestBase("import-record-inputs")

    let png = Array.append [| 0x89uy; 0x50uy; 0x4Euy; 0x47uy; 0x0Duy; 0x0Auy; 0x1Auy; 0x0Auy; 0uy; 0uy |] (Array.init 64 byte)

    let fixture (declared: string) =
        RecordKit.write [ "menu"; "out"; "locks"; "obj" ]
            [ "menu/menu.csproj",
                RecordKit.sdkProject "<TargetFramework>net8.0</TargetFramework>"
                    "<PackageReference Include=\"Newtonsoft.Json\" Version=\"13.0.3\" />"
                |> fun t -> t.Replace ("</Project>", sprintf "  <ItemGroup Condition=\"'$(XakeImport)' == 'true'\"><XakeImportInput Include=\"%s\" /></ItemGroup>\n  <Target Name=\"Menus\" BeforeTargets=\"CoreCompile\">\n    <Copy SourceFiles=\"icon.png\" DestinationFiles=\"$(IntermediateOutputPath)Menus.bin\" />\n    <ItemGroup><_CoreCompileResourceInputs Include=\"$(IntermediateOutputPath)Menus.bin\" LogicalName=\"Menus.bin\" /></ItemGroup>\n  </Target>\n</Project>" declared)
              "menu/C.cs", "namespace Menu { public class C { } }\n"
              "menu/menu.src", "menu Main\n  item Open\n" ]
        File.WriteAllBytes ("menu/icon.png", png)

    let imports () =
        let doc = Lock.read (Roots.builtin (Directory.GetCurrentDirectory ())) (RecordKit.lockOf "menu" "Release")
        [ for h in doc.Entries.Head.Evaluation.Imports -> Path.GetFileName h.Path, h.Sha256 ]

    let staleWith (options: ExecOptions) label =
        let stale = ref []
        RecordKit.run options label [ label => recipe { let! s = Locks.staleWith [] [ RecordKit.lockOf "menu" "Release" ] in stale.Value <- s } ] [ label ]
        stale.Value |> List.collect snd

    [<Test>]
    member x.``a declared input is recorded by its kind; an edited image makes the lock stale``() =
        // a package's file and a generated one are left out
        fixture "menu.src;icon.png;$([MSBuild]::EnsureTrailingSlash('$(NuGetPackageRoot)'))newtonsoft.json/13.0.3/newtonsoft.json.nuspec;$(IntermediateOutputPath)Menus.bin"
        RecordKit.import x.TestOptions "import-inputs" RecordKit.recordDefault [ "menu/menu.csproj" ] |> ignore
        let recorded = imports ()
        Assert.That(recorded |> List.map fst, Is.EquivalentTo [ "menu.csproj"; "menu.src"; "icon.png" ])
        // text by its content with CRLF read as LF, binary by its bytes
        Assert.That(recorded |> List.find (fst >> (=) "menu.src") |> snd, Is.EqualTo (FileHash.textSha256 (Path.GetFullPath "menu/menu.src")))
        Assert.That(recorded |> List.find (fst >> (=) "icon.png") |> snd, Is.EqualTo (Csc.sha256 "menu/icon.png"))
        Assert.That(File.ReadAllBytes "locks/menu/Release.files/net8.0/Menus.bin", Is.EqualTo png)
        RecordKit.build x.TestOptions "build-inputs-1" "Release"
        Assert.That(staleWith x.TestOptions "stale-1", Is.Empty)
        // line ends alone: current
        File.WriteAllText ("menu/menu.src", "menu Main\r\n  item Open\r\n")
        Assert.That(staleWith x.TestOptions "stale-2", Is.Empty)
        // one byte of the image: stale, at build and in check
        File.WriteAllBytes ("menu/icon.png", Array.append png [| 1uy |])
        let e = Assert.Catch(fun () -> RecordKit.build x.TestOptions "build-inputs-2" "Release")
        Assert.That(string e, Does.Contain "/menu/icon.png' changed since the import that wrote it; run the import again")
        Assert.That(staleWith x.TestOptions "stale-3" |> String.concat "\n", Does.Contain "/menu/icon.png' changed since the import")
        RecordKit.build { x.TestOptions with ScriptVars = [ "LOCK_STALE", "warn" ] } "build-inputs-3" "Release"
        Assert.That(File.ReadAllText "build-inputs-3.log", Does.Contain "is stale")
        // imported again: current, the new image beside the lock
        RecordKit.import x.TestOptions "import-inputs-2" RecordKit.recordDefault [ "menu/menu.csproj" ] |> ignore
        Assert.That(staleWith x.TestOptions "stale-4", Is.Empty)
        Assert.That(File.ReadAllBytes "locks/menu/Release.files/net8.0/Menus.bin", Is.EqualTo (Array.append png [| 1uy |]))

    [<Test>]
    member x.``a declared input that does not exist fails the import, naming it``() =
        fixture "menu.src;missing.src"
        let e = Assert.Catch(fun () -> RecordKit.import x.TestOptions "import-missing" RecordKit.recordDefault [ "menu/menu.csproj" ] |> ignore)
        Assert.That(string e, Does.Contain "'menu' (Release|net8.0): the declared input (XakeImportInput)")
        Assert.That(string e, Does.Contain "/menu/missing.src' does not exist")


/// `Import.record` of a chain of project references (c -> b -> a): the transitive reference
/// is a `project:` identity too, and a referenced project outside the import fails it.
[<TestFixture>]
type ``Import record project chain``() =
    inherit XakeTestBase("import-record-chain")

    let fixture () =

        RecordKit.write [ "a"; "b"; "c"; "out"; "locks"; "obj" ]
            [ "a/a.csproj", RecordKit.sdkProject "<TargetFramework>net8.0</TargetFramework>" ""
              "a/A.cs", "namespace A { public class X { } }\n"
              "b/b.csproj", RecordKit.sdkProject "<TargetFramework>net8.0</TargetFramework>" "<ProjectReference Include=\"../a/a.csproj\" />"
              "b/B.cs", "namespace B { public class Y : A.X { } }\n"
              "c/c.csproj", RecordKit.sdkProject "<TargetFramework>net8.0</TargetFramework>" "<ProjectReference Include=\"../b/b.csproj\" />"
              "c/C.cs", "namespace C { public class Z : B.Y { A.X x; } }\n" ]

    [<Test>]
    member x.``a transitive project reference is a project identity, built from its own lock``() =
        fixture ()
        RecordKit.import x.TestOptions "import-chain" RecordKit.recordDefault [ "a/a.csproj"; "b/b.csproj"; "c/c.csproj" ] |> ignore
        // the SDK pin warning, when there is one: once for the import, not once per project
        let pinWarnings = Text.RegularExpressions.Regex.Matches(File.ReadAllText "import-chain.log", "pin the \\.NET SDK|pins the \\.NET SDK").Count
        Assert.That(pinWarnings, Is.LessThanOrEqualTo 1)
        if pinWarnings = 1 then Assert.That(File.ReadAllText "import-chain.log", Does.Contain "3 projects ('a', 'b', 'c'): their locks pin")
        let c = File.ReadAllText (RecordKit.lockOf "c" "Release")
        Assert.That(c, Does.Contain "\"Id\": \"project:a\"")
        Assert.That(c, Does.Contain "\"Id\": \"project:b\"")
        Assert.That(c, Does.Contain "{ \"Name\": \"a\", \"Configuration\": \"Release\", \"Framework\": \"net8.0\", \"Path\": \"$(ProjectRoot)/out/Release/net8.0/a/a.dll\" }")
        RecordKit.build x.TestOptions "build-chain" "Release"
        for p in [ "a"; "b"; "c" ] do Assert.That(File.Exists (sprintf "out/Release/net8.0/%s/%s.dll" p p), p)

    [<Test>]
    member x.``a project file edited since the import fails the build: run the import again``() =
        fixture ()
        RecordKit.import x.TestOptions "import-stale" RecordKit.recordDefault [ "a/a.csproj"; "b/b.csproj"; "c/c.csproj" ] |> ignore
        RecordKit.build x.TestOptions "build-stale-1" "Release"
        File.AppendAllText ("b/b.csproj", "<!-- a PackageReference would go here -->\n")
        let e = Assert.Catch(fun () -> RecordKit.build x.TestOptions "build-stale-2" "Release")
        Assert.That(string e, Does.Contain "/b/b.csproj' changed since the import that wrote it; run the import again")
        // what a script's check target asks (`Locks.staleWith`, `Locks.check`)
        let locks = [ for p in [ "a"; "b"; "c" ] -> RecordKit.lockOf p "Release" ]
        let stale = ref []
        RecordKit.run x.TestOptions "stale-with" [ "stale-with" => recipe { let! s = Locks.staleWith [] locks in stale.Value <- s } ] [ "stale-with" ]
        Assert.That(stale.Value |> List.map fst, Is.EqualTo [ RecordKit.lockOf "b" "Release" ])
        Assert.That(stale.Value |> List.collect snd |> String.concat "\n", Does.Contain "/b/b.csproj' changed since the import that wrote it; run the import again")
        let e2 = Assert.Catch(fun () -> RecordKit.run x.TestOptions "check" [ "check" => Locks.check locks ] [ "check" ])
        Assert.That(string e2, Does.Contain "/b/b.csproj' changed since the import")
        // a warning only, when asked for (not under CI)
        RecordKit.build { x.TestOptions with ScriptVars = [ "LOCK_STALE", "warn" ] } "build-stale-3" "Release"
        // a message, so the default console shows it
        Assert.That(File.ReadAllText "build-stale-3.log", Does.Match "\\[MSG\\].*warning: .*is stale")
        // imported again: the build is quiet
        RecordKit.import x.TestOptions "import-stale-2" RecordKit.recordDefault [ "a/a.csproj"; "b/b.csproj"; "c/c.csproj" ] |> ignore
        RecordKit.build x.TestOptions "build-stale-4" "Release"
        Assert.That(File.ReadAllText "build-stale-4.log", Does.Not.Contain "is stale")

    [<Test>]
    member x.``a referenced project the import does not record fails it, naming both``() =
        fixture ()
        let e = Assert.Catch(fun () -> RecordKit.import x.TestOptions "import-partial" RecordKit.recordDefault [ "b/b.csproj"; "c/c.csproj" ] |> ignore)
        let message = string e
        Assert.That(message, Does.Contain "/a/a.csproj', which this import does not record")
        Assert.That(message, Does.Contain "/b/b.csproj' (Release|net8.0) references")
        Assert.That(File.Exists (RecordKit.lockOf "c" "Release"), Is.False)


/// `Import.record` of a WPF project (S69): its markup compiler runs against the referenced
/// projects' outputs built from their locks; the generated sources and `g.resources` go into
/// its lock, the XAML into its inputs. A folder of its own: the build takes every description
/// in it.
[<TestFixture>]
type ``Import record WPF``() =
    inherit XakeTestBase("import-record-wpf")

    /// A library and a WPF library referencing it, for .NET and .NET Framework (whose temporary
    /// assembly project needs the reference assemblies package): a window with code-behind
    /// (`x:Class`, pass one) holding an object of the library, a page whose root is the
    /// project's own type (pass two, the temporary assembly) and a `Resource` file. The library's
    /// version is explicit: msbuild takes an environment variable `VERSION` as `$(Version)` (the
    /// release workflow exports one)
    let wpfFixture () =
        let presentation = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\""
        RecordKit.write [ "lib"; "wpf"; "out"; "locks"; "obj" ]
            [ "lib/lib.csproj", RecordKit.sdkProject "<TargetFramework>netstandard2.0</TargetFramework><Version>1.0.0</Version>" ""
              "lib/Greeter.cs", "namespace Lib { public class Greeter { public string Name { get; set; } = \"lib\"; } }\n"
              "wpf/wpf.csproj",
                RecordKit.sdkProject "<TargetFrameworks>net8.0-windows;net472</TargetFrameworks><UseWPF>true</UseWPF><EnableWindowsTargeting>true</EnableWindowsTargeting>"
                    "<ProjectReference Include=\"../lib/lib.csproj\" /><Resource Include=\"data.txt\" />"
              "wpf/MainWindow.xaml",
                sprintf "<Window x:Class=\"Wpf.MainWindow\" %s xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:lib=\"clr-namespace:Lib;assembly=lib\">\n  <Window.Resources><lib:Greeter x:Key=\"greeter\" Name=\"xaml\" /></Window.Resources>\n</Window>\n" presentation
              "wpf/MainWindow.xaml.cs", "namespace Wpf { public partial class MainWindow : System.Windows.Window { public MainWindow() { InitializeComponent(); } } }\n"
              "wpf/Panel.cs", "namespace Wpf { public class Panel : System.Windows.Controls.StackPanel { } }\n"
              "wpf/Local.xaml", sprintf "<local:Panel %s xmlns:local=\"clr-namespace:Wpf\" />\n" presentation
              "wpf/data.txt", "a resource\n" ]

    [<Test>]
    member x.``a WPF project records after its references are built, and builds from its lock``() =
        wpfFixture ()
        RecordKit.import x.TestOptions "import-lib" RecordKit.recordDefault [ "lib/lib.csproj" ] |> ignore
        // the markup compiler loads the referenced assembly: not built yet, the import says so
        let e = Assert.Catch(fun () -> RecordKit.import x.TestOptions "import-wpf-early" RecordKit.recordDefault [ "wpf/wpf.csproj" ] |> ignore)
        Assert.That(string e, Does.Contain "compiles XAML")
        Assert.That(string e, Does.Contain "/lib/lib.csproj'")
        Assert.That(string e, Does.Contain "is not built")
        Assert.That(File.Exists (RecordKit.lockOf "wpf" "Release"), Is.False)
        RecordKit.build x.TestOptions "build-lib" "Release"
        // a reference to a project an earlier import recorded (its lock exists)
        RecordKit.import x.TestOptions "import-wpf" RecordKit.recordDefault [ "wpf/wpf.csproj" ] |> ignore
        let lock = File.ReadAllText (RecordKit.lockOf "wpf" "Release")
        Assert.That(lock, Does.Contain "MainWindow.g.cs")
        Assert.That(lock, Does.Contain "GeneratedInternalTypeHelper.g.cs")
        Assert.That(lock, Does.Contain "\"project:lib\"")
        for input in [ "wpf/MainWindow.xaml"; "wpf/Local.xaml"; "wpf/data.txt" ] do
            Assert.That(lock, Does.Contain input, sprintf "an input of the import: %s" input)
        // the BAML names the referenced project's assembly with the version the markup compiler loaded
        Assert.That(lock, Does.Contain "\"lib, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null\"")
        RecordKit.build x.TestOptions "build-wpf" "Release"
        for fwk in [ "net8.0-windows"; "net472" ] do
            Assert.That(File.Exists (sprintf "locks/wpf/Release.files/%s/wpf.g.resources" fwk), Is.True, fwk)
            let _, _, resources = RecordKit.metadata (sprintf "out/Release/%s/wpf/wpf.dll" fwk)
            Assert.That(resources, Does.Contain "wpf.g.resources", fwk)
        // the referenced project's version changed and only it imported again: the recorded BAML
        // names the old one, the build says so; the WPF project imported again builds
        File.WriteAllText ("lib/lib.csproj", RecordKit.sdkProject "<TargetFramework>netstandard2.0</TargetFramework><Version>2.0.0</Version>" "")
        RecordKit.import x.TestOptions "import-lib-2" RecordKit.recordDefault [ "lib/lib.csproj" ] |> ignore
        // the build takes every description: lib first, then wpf against its new output
        let older = Assert.Catch(fun () -> RecordKit.build x.TestOptions "build-wpf-older" "Release")
        Assert.That(string older, Does.Contain "names 'lib, Version=1.0.0.0")
        Assert.That(string older, Does.Contain "the build references 'lib, Version=2.0.0.0")
        Assert.That(string older, Does.Contain "run the import again")
        RecordKit.import x.TestOptions "import-wpf-2" RecordKit.recordDefault [ "wpf/wpf.csproj" ] |> ignore
        Assert.That(File.ReadAllText (RecordKit.lockOf "wpf" "Release"), Does.Contain "\"lib, Version=2.0.0.0, Culture=neutral, PublicKeyToken=null\"")
        RecordKit.build x.TestOptions "build-wpf-2" "Release"
        // an edited XAML: the recorded g.resources is stale, the build says so
        File.AppendAllText ("wpf/Local.xaml", "<!-- edited -->\n")
        let stale = Assert.Catch(fun () -> RecordKit.build x.TestOptions "build-wpf-stale" "Release")
        Assert.That(string stale, Does.Contain "run the import again")

    /// Acceptance 9 of the version token: the BAML (`g.resources`) and `Recorded.Markup` name
    /// `AssemblyVersion` only, which the marker does not reach, so they are the same with and
    /// without `RecordOptions.VersionToken`. The library takes its version from `VersionPrefix`
    /// here (the token reaches it); `VERSION` is emptied for the import without the option, which
    /// would take it as `$(Version)`.
    [<Test>]
    member x.``the BAML and Recorded.Markup are the same with and without the version token``() =
        let fwks = [ "net8.0-windows"; "net472" ]
        let recordWith (label: string) (record: Import.RecordOptions) (settings: Locks.Settings) =
            wpfFixture ()
            File.WriteAllText ("lib/lib.csproj", RecordKit.sdkProject "<TargetFramework>netstandard2.0</TargetFramework><VersionPrefix>1.0.0</VersionPrefix>" "")
            RecordKit.import x.TestOptions (label + "-lib") record [ "lib/lib.csproj" ] |> ignore
            RecordKit.buildWith x.TestOptions (label + "-build-lib") "Release" settings
            RecordKit.import x.TestOptions (label + "-wpf") record [ "wpf/wpf.csproj" ] |> ignore
            let doc = Lock.read (Roots.builtin (Directory.GetCurrentDirectory ())) (RecordKit.lockOf "wpf" "Release")
            let markup = [ for e in doc.Entries -> e.Framework, e.Recorded |> Option.map (fun r -> r.Markup) |> Option.defaultValue [] ] |> List.sort
            let resources = [ for fwk in fwks -> fwk, File.ReadAllBytes (sprintf "locks/wpf/Release.files/%s/wpf.g.resources" fwk) ]
            File.ReadAllText (RecordKit.lockOf "lib" "Release"), File.ReadAllText (RecordKit.lockOf "wpf" "Release"), markup, resources
        let saved = Environment.GetEnvironmentVariable "VERSION"
        Environment.SetEnvironmentVariable ("VERSION", null)
        try
            let libPlain, _, markupPlain, resourcesPlain = recordWith "plain" RecordKit.recordDefault Locks.Settings.Default
            let token = { RecordKit.recordDefault with VersionToken = true }
            let settings = { Locks.Settings.Default with VersionSuffixes = [ "**", recipe { return "ci.1" } ] }
            let libToken, wpfToken, markupToken, resourcesToken = recordWith "token" token settings
            // the option is in effect: both locks carry the token, the plain one does not
            Assert.That(libPlain, Does.Not.Contain "$(Version)")
            Assert.That(libToken, Does.Contain "\"Version\": \"$(Version)\"")
            Assert.That(wpfToken, Does.Contain "\"Version\": \"$(Version)\"")
            Assert.That(markupToken, Is.EqualTo markupPlain)
            Assert.That(markupToken |> List.collect snd, Does.Contain "lib, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null")
            for (fwk, plain), (_, token) in List.zip resourcesPlain resourcesToken do
                Assert.That(token, Is.EqualTo plain, fwk + ": wpf.g.resources")
            // and it builds with a suffix
            RecordKit.buildWith x.TestOptions "token-build" "Release" settings
            for fwk in fwks do
                Assert.That(Apps.informationalVersion (Path.GetFullPath (sprintf "out/Release/%s/wpf/wpf.dll" fwk)), Is.EqualTo (Some "1.0.0-ci.1"), fwk)
        finally
            Environment.SetEnvironmentVariable ("VERSION", saved)


/// `Import.record` takes `Page` items or `UseWPF` alone for no WPF project, and writes no host
/// path into a description whose output folder lies outside the project (S70).
[<TestFixture>]
type ``Import record WPF detection and descriptions``() =
    inherit XakeTestBase("import-record-refusals")

    [<Test>]
    member x.``Page items or UseWPF alone are not WPF: recorded as before, no XAML among the inputs``() =
        RecordKit.write [ "pages"; "wpfcode"; "out"; "locks"; "obj" ]
            [ "pages/pages.csproj", RecordKit.sdkProject "<TargetFramework>net8.0</TargetFramework>" "<Page Include=\"X.xaml\" />"
              "pages/X.xaml", "<x />\n"
              "pages/C.cs", "class C { }\n"
              "wpfcode/wpfcode.csproj", RecordKit.sdkProject "<TargetFramework>net472</TargetFramework><UseWPF>true</UseWPF>" ""
              "wpfcode/C.cs", "class C { }\n" ]
        RecordKit.import x.TestOptions "import-pages" RecordKit.recordDefault [ "pages/pages.csproj"; "wpfcode/wpfcode.csproj" ] |> ignore
        Assert.That(File.Exists (RecordKit.lockOf "pages" "Release"))
        Assert.That(File.Exists (RecordKit.lockOf "wpfcode" "Release"))
        Assert.That(File.ReadAllText (RecordKit.lockOf "pages" "Release"), Does.Not.Contain "X.xaml")

    [<Test>]
    member x.``an output folder outside the project or named by the configuration is no host path in the description``() =
        let outside = (Path.GetFullPath "elsewhere").Replace ('\\', '/')
        RecordKit.write [ "p"; "q"; "elsewhere"; "out"; "locks"; "obj" ]
            [ "p/p.csproj", RecordKit.sdkProject (sprintf "<TargetFramework>net8.0</TargetFramework><OutputPath>%s/bin/$(Configuration)/</OutputPath>" outside) ""
              "p/C.cs", "class C { }\n"
              "q/q.csproj", RecordKit.sdkProject "<TargetFramework>net8.0</TargetFramework><OutputPath>build/$(Configuration)/</OutputPath>" ""
              "q/C.cs", "class C { }\n" ]
        RecordKit.import x.TestOptions "import-excludes" RecordKit.recordDefault [ "p/p.csproj"; "q/q.csproj" ] |> ignore
        let p, q = File.ReadAllText "p/xake.project.json", File.ReadAllText "q/xake.project.json"
        Assert.That(p, Does.Not.Contain outside)
        Assert.That(p, Does.Not.Contain (x.TestOptions.ProjectRoot.Replace('\\', '/').TrimEnd('/')))
        Assert.That(q, Does.Contain "\"!build/*/**/*\"")
        Assert.That(q, Does.Not.Contain "Debug")


/// `Import.record` checks the files the compiler's switches name, not only the references:
/// an `.editorconfig` above the repository fails the import; a key file in a declared root is
/// written by its token.
[<TestFixture>]
type ``Import record switch files``() =
    inherit XakeTestBase("import-record-switch")

    let here () = (Directory.GetCurrentDirectory ()).Replace ('\\', '/')
    let fixture () =
        for f in [ ".editorconfig" ] do if File.Exists f then File.Delete f
        RecordKit.write [ "repo"; "keys" ]
            [ "repo/app/app.csproj",
                RecordKit.sdkProject "<TargetFramework>net8.0</TargetFramework><SignAssembly>true</SignAssembly><AssemblyOriginatorKeyFile>../../keys/k.snk</AssemblyOriginatorKeyFile>" ""
              "repo/app/C.cs", "namespace App { public class C { } }\n"
              "keys/k.snk", "not a key: the design-time build does not read it\n" ]
    member private x.Options = { x.TestOptions with ProjectRoot = here () + "/repo" }
    member private x.Record = { RecordKit.recordDefault with Roots = [ "$(Keys)", here () + "/keys" ] }

    [<Test>]
    member x.``an editorconfig above the repository fails the import, naming it``() =
        fixture ()
        File.WriteAllText (".editorconfig", "root = true\n[*.cs]\nindent_size = 4\n")
        try
            let e = Assert.Catch(fun () -> RecordKit.import x.Options "import-editorconfig" x.Record [ "app/app.csproj" ] |> ignore)
            Assert.That(string e, Does.Contain (here () + "/.editorconfig', which cannot be named portably"))
            Assert.That(File.Exists "repo/locks/app/Release.json", Is.False)
        finally File.Delete ".editorconfig"

    [<Test>]
    member x.``a key file in a declared root is written by its token``() =
        fixture ()
        RecordKit.import x.Options "import-keyfile" x.Record [ "app/app.csproj" ] |> ignore
        let lock = File.ReadAllText "repo/locks/app/Release.json"
        Assert.That(lock, Does.Contain "\"/keyfile:$(Keys)/k.snk\"")
        // without the root, the key file cannot be named
        let e = Assert.Catch(fun () -> RecordKit.import x.Options "import-keyfile-2" RecordKit.recordDefault [ "app/app.csproj" ] |> ignore)
        Assert.That(string e, Does.Contain (here () + "/keys/k.snk', which cannot be named portably"))

    [<Test>]
    member x.``a pathmap outside every root, or a switch file outside, is reported; tokens and identities are not``() =
        let roots = [ "$(NuGetPackageRoot)", "/r/pkgs"; "$(ProjectRoot)", "/r/proj"; "$(DotnetRoot)", "/r/dotnet" ]
        let c =
            { Csc.ofArgs [ "/noconfig"; "/keyfile:/opt/keys/k.snk"; "/analyzerconfig:/r/dotnet/sdk/8.0.425/x.globalconfig"; "/ruleset:/r/proj/a.ruleset"
                           "/pathmap:/r/proj/=/_/,/opt/src/=/_2/"; "/r/proj/A.cs" ] with Name = "A"; Framework = "net8.0" }
        let entry = { Lock.ofCsc c with Evaluation = { Lock.Evaluation.Empty with Project = "/r/proj/A.csproj"; Sdk = "8.0.425" }; Recorded = Some { Projects = []; Masks = []; Placed = None; App = None; Markup = []; Satellites = None } }
        let problems = Import.unportablePaths roots entry
        Assert.That(problems, Has.Length.EqualTo 2)
        Assert.That(problems.[0], Does.Contain "'/opt/keys/k.snk'")
        Assert.That(problems.[1], Does.Contain "/pathmap: maps '/opt/src/'")


/// `Import.entryOf` on a hand-made design-time build (no msbuild): the guard on preserialized
/// resources reads the recorded references, a description whose masks do not name what msbuild
/// compiles falls back to msbuild's files, and generated files are classified by kind.
[<TestFixture>]
type ``Record entry``() =
    inherit XakeTestBase("record-entry")

    let here () = (Directory.GetCurrentDirectory ()).Replace ('\\', '/')
    let sre () = here () + "/pkgs/system.resources.extensions/8.0.0/lib/net462/System.Resources.Extensions.dll"
    /// the project folder `proj` (or another name, D45: one holding reserved characters)
    let setupIn (proj: string) =
        RecordKit.write [ proj; "pkgs"; "dotnet" ]
            [ proj + "/A.cs", "class A { }\n"
              proj + "/Sub/B.cs", "class B { }\n"
              proj + "/R.resx", RecordKit.resx [ "A", "a" ]
              proj + "/obj/s/X.AssemblyInfo.cs", "[assembly: System.Reflection.AssemblyTitle(\"X\")]\r\n"
              proj + "/obj/s/X.R.resources", "compiled"
              "pkgs/system.resources.extensions/8.0.0/lib/net462/System.Resources.Extensions.dll", "dll" ]
    let setup () = setupIn "proj"
    let contextIn (proj: string) (masks: string list) : Import.RecordContext =
        let dir = here () + "/" + proj
        let description =
            Description.parse (sprintf "{ \"name\": \"X\", \"project\": \"X.csproj\", \"language\": \"csharp\", \"frameworks\": [ \"net472\" ], \"sources\": [ %s ] }"
                                   (masks |> List.map (sprintf "\"%s\"") |> String.concat ", "))
        { Root = here (); ProjectFile = dir + "/X.csproj"; ProjectDir = dir; Description = description
          DescriptionFile = dir + "/xake.project.json"; PackageRoot = here () + "/pkgs"
          Pin = Lock.NoGlobalJson; PinFile = None; Pin' = ""; Inputs = []; OutOf = RecordKit.outOf
          LockOf = (fun name cfg -> here () + "/" + RecordKit.lockOf name cfg); Imported = [ dir + "/X.csproj" ]; VersionMarker = None; Roots = [] }
    let context = contextIn "proj"
    let dumpIn (proj: string) (references: string list) (preserialized: bool) : Import.Dump =
        let dir = here () + "/" + proj
        let args =
            [ "/noconfig"; "/target:library"; "/out:obj/s/X.dll" ]
            @ (references |> List.map (sprintf "/reference:%s"))
            @ [ "/resource:obj/s/X.R.resources"; "/resource:obj/s/X.exe.licenses"; "A.cs"; "Sub/B.cs"; "obj/s/X.AssemblyInfo.cs" ]
        { Props =
            Map [ "AssemblyName", "X"; "TargetFramework", "net472"; "TargetFrameworkIdentifier", ".NETFramework"
                  "NETCoreSdkVersion", "8.0.425"; "NetCoreRoot", here () + "/dotnet"; "RoslynTargetsPath", here () + "/dotnet/sdk/8.0.425/Roslyn"
                  "MSBuildProjectFullPath", dir + "/X.csproj"
                  "GenerateResourceUsePreserializedResources", (if preserialized then "true" else "false") ]
          Items =
            Map [ "CscCommandLineArgs", args |> List.map (fun a -> a, Map.empty)
                  "EmbeddedResource", [ dir + "/R.resx", Map [ "OutputResource", "obj/s/X.R.resources" ] ] ] }
    let dump = dumpIn "proj"

    [<Test>]
    member x.``generated files: known text kinds in the lock, any other kind copied, a compiled resx compiled again``() =
        setup ()
        let licenses = [| 0uy; 255uy; 13uy; 10uy; 0xC3uy; 0x28uy |]
        File.WriteAllBytes ("proj/obj/s/X.exe.licenses", licenses)
        let binaryDir = here () + "/locks/X/Release.files/net472"
        let entry, _, binaries = Import.entryOf (context [ "**/*.cs"; "!obj/**/*" ]) "Release" "net472" (here () + "/proj/obj/s") binaryDir (dump [] false)
        Assert.That(binaries, Is.EqualTo [ binaryDir + "/X.exe.licenses", licenses ])
        let c = entry.Compilation
        Assert.That(c.Options, Does.Contain ("/resource:" + binaryDir + "/X.exe.licenses"))
        Assert.That(c.Generated |> List.map fst, Is.EqualTo [ here () + "/obj/xake/X/net472/Release/X.AssemblyInfo.cs" ])
        Assert.That(snd c.Generated.Head, Does.Not.Contain "\r")
        Assert.That(c.Resources, Is.EqualTo [ here () + "/proj/R.resx", here () + "/obj/xake/X/net472/Release/X.R.resources" ])
        Assert.That(Import.isRecordedText "a/X.GlobalUsings.g.cs" && Import.isRecordedText "x.editorconfig", Is.True)
        Assert.That(Import.isRecordedText "X.g.resources" || Import.isRecordedText "X.exe.licenses" || Import.isRecordedText "X.res", Is.False)

    [<Test>]
    member x.``preserialized resources on .NET Framework need System.Resources.Extensions among the recorded references``() =
        setup ()
        File.WriteAllText ("proj/obj/s/X.exe.licenses", "")
        let entryOf refs preserialized = Import.entryOf (context [ "**/*.cs"; "!obj/**/*" ]) "Release" "net472" (here () + "/proj/obj/s") (here () + "/b") (dump refs preserialized)
        let e = Assert.Catch(fun () -> entryOf [] true |> ignore)
        Assert.That(e.Message, Does.Contain "reference the package System.Resources.Extensions")
        let entry, _, _ = entryOf [ sre () ] true
        Assert.That(entry.Dependencies.References |> List.map (fun r -> r.Path), Is.EqualTo [ sre () ])
        // not asked for: no guard
        entryOf [] false |> ignore

    [<Test>]
    member x.``masks that do not name msbuild's files: a warning, and the lock keeps msbuild's files only``() =
        setup ()
        File.WriteAllText ("proj/obj/s/X.exe.licenses", "")
        File.WriteAllText ("proj/Extra.cs", "class Extra { }\n")
        let entry, warnings, _ = Import.entryOf (context [ "**/*.cs"; "!obj/**/*" ]) "Release" "net472" (here () + "/proj/obj/s") (here () + "/b") (dump [] false)
        Assert.That(entry.Recorded.Value.Masks, Is.Empty)
        Assert.That(warnings |> String.concat "\n", Does.Contain "extra: Extra.cs")
        Assert.That(entry.Compilation.Sources |> List.filter (fun s -> s.EndsWith ".cs" && not (s.Contains "/obj/")),
                    Is.EqualTo [ here () + "/proj/A.cs"; here () + "/proj/Sub/B.cs" ])
        // the masks that do name them are kept, absolute
        File.Delete "proj/Extra.cs"
        let entry, warnings, _ = Import.entryOf (context [ "**/*.cs"; "!obj/**/*" ]) "Release" "net472" (here () + "/proj/obj/s") (here () + "/b") (dump [] false)
        Assert.That(warnings, Is.Empty)
        Assert.That(entry.Recorded.Value.Masks, Is.EqualTo [ here () + "/proj/**/*.cs"; "!" + here () + "/proj/obj/**/*" ])

    /// D45: a project folder holding reserved characters (`(x86)`, `[1]`) is recorded with them
    /// escaped, the masks expand to msbuild's files, and the lock text reads back to the masks.
    [<Test>]
    member x.``a project folder with reserved characters is recorded with escaped masks``() =
        let proj = "p (x86)[1]"
        setupIn proj
        File.WriteAllText (proj + "/obj/s/X.exe.licenses", "")
        let entry, warnings, _ =
            Import.entryOf (contextIn proj [ "**/*.cs"; "!obj/**/*" ]) "Release" "net472" (here () + "/" + proj + "/obj/s") (here () + "/b") (dumpIn proj [] false)
        Assert.That(warnings, Is.Empty)
        let escaped = PatternAst.escapePath (here ()) + "/p \\(x86\\)\\[1\\]"
        Assert.That(entry.Recorded.Value.Masks, Is.EqualTo [ escaped + "/**/*.cs"; "!" + escaped + "/obj/**/*" ])
        let roots = [ "$(ProjectRoot)", here () + "/" + proj ]
        let masks = entry.Recorded.Value.Masks
        Assert.That(masks |> List.map (Roots.tokenizeMask roots), Is.EqualTo [ "$(ProjectRoot)/**/*.cs"; "!$(ProjectRoot)/obj/**/*" ])
        Assert.That(masks |> List.map (Roots.tokenizeMask roots >> Roots.expandMask roots), Is.EqualTo masks)
        // the masks expand (`Described.expand`'s fileset) to the sources msbuild compiles
        let (Filelist files) = (Described.filesetOf masks).Value |> Fileset.toFileList (here ())
        Assert.That(files |> List.map (fun f -> f.Name) |> List.sort,
                    Is.EqualTo [ here () + "/" + proj + "/A.cs"; here () + "/" + proj + "/Sub/B.cs" ])

    /// The same project with msbuild's items in Windows' order (`\\` spelling) and in macOS's
    /// order records the same entry: sources, `Placed`, and the item switches.
    [<Test>]
    member x.``items in Windows' and macOS's globbing order record the same lock``() =
        setup ()
        File.WriteAllText ("proj/obj/s/X.exe.licenses", "")
        for f in SourceOrderProbe.mac do
            Directory.CreateDirectory (Path.GetDirectoryName (Path.Combine ("proj", f))) |> ignore
            File.WriteAllText ("proj/" + f, "class C { }\n")
        // one glob over A.cs, Sub/B.cs and the probe's files, sorted on each OS's spelling
        let files = [ "A.cs"; "Sub/B.cs" ] @ SourceOrderProbe.mac
        let dumpOf (separator: char) (data: string list) =
            let d = dump [] false
            let args =
                [ "/noconfig"; "/target:library"; "/out:obj/s/X.dll"; "/resource:obj/s/X.R.resources" ]
                @ (SourceOrderProbe.sortWith separator data |> List.map (fun r -> sprintf "/resource:%s,X.%s" r (r.Replace ('/', '.'))))
                @ (SourceOrderProbe.sortWith separator data |> List.map (sprintf "/additionalfile:%s"))
                @ SourceOrderProbe.sortWith separator files @ [ "obj/s/X.AssemblyInfo.cs" ]
            { d with Items = d.Items |> Map.add "CscCommandLineArgs" (args |> List.map (fun a -> a, Map.empty)) }
        let record separator =
            let d = dumpOf separator [ "Data/a.txt"; "Data/Sub/b.txt"; "DataX/c.txt"; "Data_1.txt" ]
            let entry, warnings, _ = Import.entryOfWith separator (context [ "**/*.cs"; "!obj/**/*" ]) "Release" "net472" (here () + "/proj/obj/s") (here () + "/b") d
            Assert.That(warnings, Is.Empty)
            entry
        let mac, windows = record '/', record '\\'
        Assert.That(SourceOrderProbe.sortWith '\\' files, Is.Not.EqualTo (SourceOrderProbe.sortWith '/' files))
        Assert.That(windows.Compilation.Sources, Is.EqualTo mac.Compilation.Sources)
        Assert.That(windows.Compilation.Options, Is.EqualTo mac.Compilation.Options)
        Assert.That(windows, Is.EqualTo mac)
        let doc entry : Lock.Document = { Configuration = "Release"; Properties = []; Entries = [ entry ] }
        let roots = [ "$(ProjectRoot)", here () ]
        Assert.That(Lock.format roots (doc windows), Is.EqualTo (Lock.format roots (doc mac)))
        // msbuild's own order on macOS is recorded as is
        Assert.That(mac.Compilation.Sources |> List.filter (fun s -> not (s.Contains "/obj/")),
                    Is.EqualTo (SourceOrderProbe.sortWith '/' files |> List.map (fun f -> here () + "/proj/" + f)))


/// One synthesized restore downloads one version of an id: the fetch of a recorded lock set
/// (each project's own restore graph) splits the packages into rounds of distinct ids.
[<TestFixture>]
type ``Restore rounds``() =

    [<Test>]
    member x.``packages of one id in several versions go into separate rounds``() =
        let rounds = Restore.rounds [ "Azure.Core", "1.47.1"; "Castle.Core", "4.4.0"; "azure.core", "1.51.1"; "Azure.Core", "1.47.1"; "Azure.Core", "2.0.0" ]
        Assert.That(rounds, Is.EqualTo [ [ "Azure.Core", "1.47.1"; "Castle.Core", "4.4.0" ]; [ "azure.core", "1.51.1" ]; [ "Azure.Core", "2.0.0" ] ])
        Assert.That(Restore.rounds [], Is.Empty)


/// A compile under the compiler server whose analyzer crashes (AD0001, S72) is reported with
/// the analyzer and compiled once more in a fresh compiler process.
[<TestFixture>]
type ``Compile under the compiler server``() =
    inherit XakeTestBase("compile-server")

    /// throws in a compilation action when it runs inside VBCSCompiler, never in a csc process
    let crash =
        "using System;\nusing System.Collections.Immutable;\nusing Microsoft.CodeAnalysis;\nusing Microsoft.CodeAnalysis.Diagnostics;\n"
        + "namespace Crash {\n  [DiagnosticAnalyzer(LanguageNames.CSharp)]\n  public class UnderServer : DiagnosticAnalyzer {\n"
        + "    static readonly DiagnosticDescriptor D = new DiagnosticDescriptor(\"CR1\", \"t\", \"m\", \"c\", DiagnosticSeverity.Warning, true);\n"
        + "    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(D);\n"
        + "    public override void Initialize(AnalysisContext c) {\n      c.EnableConcurrentExecution();\n      c.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);\n"
        + "      c.RegisterCompilationAction(_ => { if (string.Join(\" \", Environment.GetCommandLineArgs()).Contains(\"VBCSCompiler\")) throw new InvalidOperationException(\"under the server\"); });\n"
        + "    }\n  }\n}\n"

    [<Test>]
    member x.``an analyzer crash under the server is retried once without it``() =
        RecordKit.write [ "analyzer"; "app"; "out"; "locks"; "obj" ]
            [ "analyzer/analyzer.csproj",
                RecordKit.sdkProject "<TargetFramework>netstandard2.0</TargetFramework><EnforceExtendedAnalyzerRules>true</EnforceExtendedAnalyzerRules><NoWarn>RS1036;RS2008</NoWarn>"
                    "<PackageReference Include=\"Microsoft.CodeAnalysis.Common\" Version=\"4.5.0\" PrivateAssets=\"all\" />"
              "analyzer/Crash.cs", crash
              "app/app.csproj",
                RecordKit.sdkProject "<TargetFramework>net8.0</TargetFramework><TreatWarningsAsErrors>true</TreatWarningsAsErrors>"
                    "<Analyzer Include=\"../analyzer/bin/Release/netstandard2.0/analyzer.dll\" />"
              "app/C.cs", "namespace App { public class C { } }\n" ]
        RecordKit.runDotnet "analyzer" [ "build"; "-c"; "Release" ]
        RecordKit.import x.TestOptions "import-crash" RecordKit.recordDefault [ "app/app.csproj" ] |> ignore
        Assert.That(File.ReadAllText (RecordKit.lockOf "app" "Release"), Does.Contain "analyzer.dll")
        // a fresh server: one left running (an earlier run's, holding the previous analyzer.dll of
        // this path, or another fixture's dying on its keepalive) rejects the compile, and the
        // client falls back to a csc process silently, where the analyzer does not crash
        RecordKit.runDotnet "." [ "build-server"; "shutdown"; "--vbcscompiler" ]
        RecordKit.build { x.TestOptions with ScriptVars = [ "CSC_SERVER", "on" ] } "build-crash" "Release"
        let log = File.ReadAllText "build-crash.log"
        Assert.That(log, Does.Contain "an analyzer crashed under the compiler server (AD0001): Crash.UnderServer (System.InvalidOperationException); compiling once more without the server")
        Assert.That(File.Exists "out/Release/net8.0/app/app.dll", Is.True)
        // without the server, the analyzer does not crash: no retry, nothing said
        Directory.Delete ("out", true)
        RecordKit.build x.TestOptions "build-crash-2" "Release"
        Assert.That(File.ReadAllText "build-crash-2.log", Does.Not.Contain "AD0001")

    [<Test; Platform(Exclude = "Win")>]
    member x.``a compile under the server carries no /errorlog``() =
        // `/errorlog:` makes csc report every diagnostic, hidden and suppressed ones included:
        // a quarter to a half more compiler CPU on each compile (0.4.2). A stand-in compiler
        // (`CscPath`) keeps the response file it is given.
        RecordKit.write [ "app"; "out"; "locks"; "obj" ]
            [ "app/app.csproj", RecordKit.sdkProject "<TargetFramework>net8.0</TargetFramework>" ""
              "app/C.cs", "namespace App { public class C { } }\n" ]
        RecordKit.import x.TestOptions "import-plain" RecordKit.recordDefault [ "app/app.csproj" ] |> ignore
        let seen = Path.GetFullPath "seen.rsp"
        let fake = Path.GetFullPath "fake-csc.sh"
        File.WriteAllText (fake, sprintf "#!/bin/sh\nfor a in \"$@\"; do case \"$a\" in @*) cat \"${a#@}\" > '%s';; esac; done\n" seen)
        File.SetUnixFileMode (fake, UnixFileMode.UserRead ||| UnixFileMode.UserWrite ||| UnixFileMode.UserExecute)
        let entry = (Lock.read (Roots.builtin (Directory.GetCurrentDirectory ())) (RecordKit.lockOf "app" "Release")).Entries.Head
        let options = { Lock.Options.Default with Run = { RunOptions.Default with Server = Shared None; CscPath = Some fake } }
        let compile = recipe {
            do! alwaysRerun ()
            do! Lock.compileWith options entry }
        RecordKit.run x.TestOptions "build-plain" [ "plain" => compile ] [ "plain" ]
        let rsp = File.ReadAllText seen
        Assert.That(rsp, Does.Contain "/analyzerconfig:")
        Assert.That(rsp, Does.Not.Contain "/errorlog:")

    [<Test>]
    member x.``the crashed analyzers are read from a SARIF error log``() =
        let sarif =
            "{ \"version\": \"2.1.0\", \"runs\": [ { \"results\": [ { \"ruleId\": \"AD0001\", \"level\": \"error\", \"message\": { \"text\": "
            + "\"Analyzer 'A.B' threw an exception of type 'System.NullReferenceException' with message 'x'.\" } }, "
            + "{ \"ruleId\": \"CS0168\", \"message\": { \"text\": \"unused\" } } ] } ] }"
        Assert.That(Lock.analyzerCrashes sarif, Is.EqualTo [ "A.B (System.NullReferenceException)" ])
        Assert.That(Lock.analyzerCrashes "{ \"runs\": [ { \"results\": [ { \"ruleId\": \"CS0168\" } ] } ] }", Is.Empty)
        // and from what csc printed
        Assert.That(Lock.analyzerCrashes "CSC : error AD0001: Analyzer 'A.B' threw an exception of type 'System.NullReferenceException' with message 'x'.",
                    Is.EqualTo [ "A.B (System.NullReferenceException)" ])
        Assert.That(Lock.analyzerCrashes "C.cs(1,1): error CS0168: Analyzer 'A.B' threw an exception of type 'X'", Is.Empty)



/// Binding redirects recorded from msbuild's app run (`Import.record`, referenced projects as
/// stand-ins): a .NET Framework WinExe whose binary resources need `System.Resources.Extensions`
/// (its resources name 4.0.0.0, the package brings 8.0.0.0: without the redirect it fails to
/// start), a .NET Framework test library (`.dll.config`, Test.Sdk), a .NET application asking
/// for redirects -- each against `dotnet build`, in the compile output and the run folder.
[<TestFixture>]
type ``Import record binding redirects``() =
    inherit XakeTestBase("import-record-redirects")

    let projects = [ "lib/lib.csproj"; "resapp/resapp.csproj"; "nfxtests/nfxtests.csproj"; "winapp/winapp.csproj" ]
    let msbuilt = [ "resapp"; "nfxtests"; "winapp" ]

    let fixture () =
        RecordKit.write [ "lib"; "resapp"; "nfxtests"; "winapp"; "out"; "run"; "locks"; "obj" ]
            [ "lib/lib.csproj", RecordKit.sdkProject "<TargetFramework>netstandard2.0</TargetFramework>" ""
              "lib/C.cs", "namespace Lib { public class C { public static string S() => \"lib\"; } }\n"
              "resapp/resapp.csproj",
                RecordKit.sdkProject
                    "<TargetFramework>net472</TargetFramework><OutputType>WinExe</OutputType><GenerateResourceUsePreserializedResources>true</GenerateResourceUsePreserializedResources>"
                    "<ProjectReference Include=\"../lib/lib.csproj\" /><PackageReference Include=\"System.Resources.Extensions\" Version=\"8.0.0\" />"
              "resapp/P.cs", "class P { static void Main() { System.Console.WriteLine(Lib.C.S() + new System.Resources.ResourceManager(\"resapp.R\", typeof(P).Assembly).GetObject(\"B\")); } }\n"
              // a binary resource: the compiled .resources name System.Resources.Extensions' reader
              "resapp/R.resx",
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<root>\n"
                + "  <resheader name=\"resmimetype\"><value>text/microsoft-resx</value></resheader>\n"
                + "  <resheader name=\"version\"><value>2.0</value></resheader>\n"
                + "  <data name=\"B\" type=\"System.Byte[], mscorlib\"><value>AQID</value></data>\n"
                + "</root>\n"
              "nfxtests/nfxtests.csproj",
                RecordKit.sdkProject "<TargetFramework>net472</TargetFramework><IsPackable>false</IsPackable>"
                    ("<ProjectReference Include=\"../lib/lib.csproj\" />"
                     + "<PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"17.6.0\" /><PackageReference Include=\"NUnit\" Version=\"3.13.3\" />"
                     + "<PackageReference Include=\"NUnit3TestAdapter\" Version=\"4.2.1\" />"
                     // a package conflict: System.Memory 4.5.5 references an older Unsafe
                     + "<PackageReference Include=\"System.Memory\" Version=\"4.5.5\" /><PackageReference Include=\"System.Runtime.CompilerServices.Unsafe\" Version=\"6.0.0\" />")
              "nfxtests/T.cs", "namespace T { [NUnit.Framework.TestFixture] public class A { [NUnit.Framework.Test] public void B() => NUnit.Framework.Assert.AreEqual(\"lib\", Lib.C.S()); } }\n"
              "winapp/winapp.csproj",
                RecordKit.sdkProject
                    "<TargetFramework>net8.0-windows</TargetFramework><EnableWindowsTargeting>true</EnableWindowsTargeting><OutputType>Exe</OutputType><AutoGenerateBindingRedirects>true</AutoGenerateBindingRedirects>"
                    "<ProjectReference Include=\"../lib/lib.csproj\" /><PackageReference Include=\"System.Memory\" Version=\"4.5.5\" />"
              "winapp/P.cs", "class P { static void Main() { System.Console.WriteLine(Lib.C.S() + new System.Memory<int>(new int[1]).Length); } }\n" ]

    /// The lock texts and the files beside them, by path.
    let recorded () =
        [ for f in Directory.GetFiles ("locks", "*", SearchOption.AllDirectories) |> Array.sort -> f.Replace ('\\', '/'), File.ReadAllText f ]

    /// The `<dependentAssembly>` blocks of a config text, in order.
    let redirectsOf (text: string) =
        [ for m in Text.RegularExpressions.Regex.Matches (text, "<dependentAssembly>[\\s\\S]*?</dependentAssembly>") -> m.Value ]

    let mutable prepared = false
    let mutable firstImport : (string * string) list = []

    member private x.Prepare () =
        if not prepared then
            fixture ()
            RecordKit.import x.TestOptions "import-1" RecordKit.recordDefault projects |> ignore
            firstImport <- recorded ()
            RecordKit.build x.TestOptions "build-1" "Release"
            RecordKit.deploy x.TestOptions "deploy-1" "Release" RunFolder.Link
            for a in msbuilt do RecordKit.runDotnet (Path.GetFullPath a) [ "build"; a + ".csproj"; "-c"; "Release"; "-p:NuGetAudit=false" ]
            prepared <- true

    /// (the recorded config, the compile output's, the run folder's, msbuild's) of a project.
    member private x.Configs (name: string) (fwk: string) (file: string) =
        x.Prepare ()
        sprintf "locks/%s/Release.files/%s/app/%s" name fwk file, sprintf "out/Release/%s/%s/%s" fwk name file,
        sprintf "run/Release/%s/%s/%s" fwk name file, sprintf "%s/bin/Release/%s/%s" name fwk file

    [<Test>]
    member x.``a .NET Framework app with binary resources: its exe.config has msbuild's redirects, byte for byte``() =
        let lockFile, out, run, theirs = x.Configs "resapp" "net472" "resapp.exe.config"
        let lock = File.ReadAllText (RecordKit.lockOf "resapp" "Release")
        Assert.That(lock, Does.Contain "{ \"Name\": \"resapp.exe.config\", \"Path\": \"$(ProjectRoot)/locks/resapp/Release.files/net472/app/resapp.exe.config\"")
        Assert.That(lock, Does.Contain "\"BindingRedirects\": true")
        let text = File.ReadAllText lockFile
        Assert.That(text, Does.Contain "<assemblyIdentity name=\"System.Resources.Extensions\" publicKeyToken=\"cc7b13ffcd2ddd51\" culture=\"neutral\" />")
        Assert.That(text, Does.Contain "<bindingRedirect oldVersion=\"0.0.0.0-8.0.0.0\" newVersion=\"8.0.0.0\" />")
        Assert.That(text, Does.Contain "<supportedRuntime version=\"v4.0\" sku=\".NETFramework,Version=v4.7.2\" />")
        for f in [ lockFile; out; run ] do
            Assert.That(File.ReadAllBytes f, Is.EqualTo (File.ReadAllBytes theirs), f)

    [<Test>]
    member x.``a .NET Framework test library: its dll.config with redirects recorded, beside it and in its run folder``() =
        let lockFile, out, run, theirs = x.Configs "nfxtests" "net472" "nfxtests.dll.config"
        let lock = File.ReadAllText (RecordKit.lockOf "nfxtests" "Release")
        Assert.That(lock, Does.Contain "\"OutputType\": \"Library\"")
        Assert.That(lock, Does.Contain "{ \"Name\": \"nfxtests.dll.config\", \"Path\": \"$(ProjectRoot)/locks/nfxtests/Release.files/net472/app/nfxtests.dll.config\"")
        Assert.That(File.ReadAllText lockFile, Does.Contain "<bindingRedirect oldVersion=\"0.0.0.0-6.0.0.0\" newVersion=\"6.0.0.0\" />")
        for f in [ lockFile; out; run ] do
            Assert.That(File.ReadAllBytes f, Is.EqualTo (File.ReadAllBytes theirs), f)

    [<Test>]
    member x.``a .NET app asking for redirects: its dll.config recorded with msbuild's redirects over the packages``() =
        let lockFile, out, run, theirs = x.Configs "winapp" "net8.0-windows" "winapp.dll.config"
        Assert.That(File.ReadAllText (RecordKit.lockOf "winapp" "Release"),
                    Does.Contain "{ \"Name\": \"winapp.dll.config\", \"Path\": \"$(ProjectRoot)/locks/winapp/Release.files/net8.0-windows/app/winapp.dll.config\"")
        let ours, msbuild = redirectsOf (File.ReadAllText lockFile), redirectsOf (File.ReadAllText theirs)
        Assert.That(ours, Is.Not.Empty)
        // msbuild may have more: a conflict seen only through a referenced project's built
        // assembly (the stand-in has no references); never fewer, in the same order
        let rec subsequence (a: string list) (b: string list) =
            match a, b with
            | [], _ -> true
            | _, [] -> false
            | x :: a', y :: b' -> if x = y then subsequence a' b' else subsequence a b'
        Assert.That(subsequence ours msbuild, sprintf "%d of ours, %d of msbuild's" ours.Length msbuild.Length)
        for f in [ out; run ] do
            Assert.That(File.ReadAllBytes f, Is.EqualTo (File.ReadAllBytes lockFile), f)

    [<Test>]
    member x.``an import after both builds records the same configs: the redirects do not depend on what is built``() =
        x.Prepare ()
        RecordKit.import x.TestOptions "import-2" RecordKit.recordDefault projects |> ignore
        Assert.That(recorded (), Is.EqualTo firstImport)


/// D45: the msbuild import writes Xake 4.0 masks: `( ) [ ] { } |` of project paths and item
/// masks escaped, msbuild's wildcards kept, `dir/**` still `dir/**/*` (D44); masks without
/// reserved characters keep their text.
[<TestFixture>]
type ``Import masks with reserved characters``() =
    inherit XakeTestBase("import-masks-reserved")

    let here () = (Directory.GetCurrentDirectory ()).Replace ('\\', '/')
    let dumpOf (dir: string) : Import.Dump =
        { Props =
            Map [ "MSBuildProjectDirectory", dir; "EnableDefaultItems", "true"; "EnableDefaultCompileItems", "true"
                  "DefaultItemExcludes", "bin/**;obj/**"; "Configuration", "Release" ]
          Items = Map.empty }
    let project (compile: string) =
        [ "X.csproj", System.Xml.Linq.XDocument.Parse (sprintf "<Project><ItemGroup>%s</ItemGroup></Project>" compile) ]
    let write (files: string list) =
        for f in files do
            Directory.CreateDirectory (Path.GetDirectoryName f) |> ignore
            File.WriteAllText (f, "class C { }\n")

    [<Test>]
    member x.``an item mask and a project folder with (x86) and [1] are escaped and expand to their files``() =
        let dir = here () + "/Foo (x86)/p[1]"
        write [ dir + "/A.cs"; dir + "/obj/G.cs"; dir + "/../Gen (x86)/[1]/B.cs"; dir + "/../Gen (x86)/[1]/sub/C.cs" ]
        let masks = Import.csharpMasks (dumpOf dir) (project @"<Compile Include=""..\Gen (x86)\[1]\**"" Exclude=""..\Gen (x86)\[1]\sub\*.cs"" />") ignore
        Assert.That(masks, Is.EqualTo [ "**/*.cs"; "!bin/**/*"; "!obj/**/*"; @"../Gen \(x86\)/\[1\]/**/*"; @"!../Gen \(x86\)/\[1\]/sub/*.cs" ])
        let full (f: string) = (Path.GetFullPath f).Replace ('\\', '/')
        Assert.That(Import.expandMasks dir masks |> List.sort,
                    Is.EqualTo ([ dir + "/A.cs"; dir + "/../Gen (x86)/[1]/B.cs" ] |> List.map full |> List.sort))
        // the absolute masks of the lock: the project folder resolved and escaped
        Assert.That(MaskText.absolute dir "**/*.cs", Is.EqualTo (PatternAst.escapePath (here ()) + @"/Foo \(x86\)/p\[1\]/**/*.cs"))
        Assert.That(MaskText.absolute dir @"../Gen \(x86\)/\[1\]/**/*", Is.EqualTo (PatternAst.escapePath (here ()) + @"/Foo \(x86\)/Gen \(x86\)/\[1\]/**/*"))

    [<Test>]
    member x.``masks without reserved characters keep their 3.x text``() =
        let dir = here () + "/plain/p"
        write [ dir + "/A.cs" ]
        let masks = Import.csharpMasks (dumpOf dir) (project @"<Compile Include=""..\Gen\**"" /><Compile Remove=""Old\*.cs"" />") ignore
        Assert.That(masks, Is.EqualTo [ "**/*.cs"; "!bin/**/*"; "!obj/**/*"; "../Gen/**/*"; "!Old/*.cs" ])
        // the absolute masks: what `Path.GetFullPath` of the joined text gave before D45
        for m in [ "**/*.cs"; "obj/**/*"; "../Gen/**/*"; "Old/*.cs"; "Sub/A.cs" ] do
            Assert.That(MaskText.absolute dir m, Is.EqualTo ((Path.GetFullPath (Path.Combine (dir, m))).Replace ('\\', '/')), m)
        // the lock text of a root without reserved characters: as `tokenizeAll` writes paths
        let roots = [ "$(ProjectRoot)", here () + "/plain" ]
        for m in [ here () + "/plain/p/**/*.cs"; "!" + here () + "/plain/p/obj/**/*" ] do
            Assert.That(Roots.tokenizeMask roots m, Is.EqualTo (Roots.tokenizeAll roots m))
            Assert.That(Roots.expandMask roots (Roots.tokenizeMask roots m), Is.EqualTo (Roots.expand roots (Roots.tokenizeAll roots m)))


/// The version as a token (`Import.RecordOptions.VersionToken`), the pure parts: the
/// project's own version in its texts, the projects' versions in a `deps.json`, the globals.
/// Pure: no msbuild.
[<TestFixture>]
type ``Version tokens``() =

    let m = Import.versionMarker

    [<Test>]
    member x.``the project's own version becomes the token, build metadata kept, a longer version left alone``() =
        let t = Import.versionTokenize "1.4.0" m
        Assert.That(t (sprintf "[assembly: AssemblyInformationalVersionAttribute(\"1.4.0-%s\")]" m), Is.EqualTo "[assembly: AssemblyInformationalVersionAttribute(\"$(Version)\")]")
        Assert.That(t (sprintf "1.4.0-%s+0123abc" m), Is.EqualTo "$(Version)+0123abc")
        Assert.That(t (sprintf "1.4.0-%s" m), Is.EqualTo "$(Version)")
        // the prefix ends a longer version, or the marker continues: not this project's version
        Assert.That(t (sprintf "11.4.0-%s" m), Is.EqualTo (sprintf "11.4.0-%s" m))
        Assert.That(t (sprintf "1.4.0-%sx" m), Is.EqualTo (sprintf "1.4.0-%sx" m))
        Assert.That(t "[assembly: AssemblyVersionAttribute(\"1.4.0.0\")]", Is.EqualTo "[assembly: AssemblyVersionAttribute(\"1.4.0.0\")]")

    [<Test>]
    member x.``a deps.json names each project's version by its runtime file``() =
        let deps =
            String.concat "\n"
                [ "{"
                  "  \"targets\": {"
                  "    \".NETCoreApp,Version=v8.0\": {"
                  sprintf "      \"app/3.1.0-%s\": {" m
                  "        \"dependencies\": {"
                  sprintf "          \"lib\": \"1.4.0-%s\"," m
                  "          \"Newtonsoft.Json\": \"13.0.3\""
                  "        },"
                  "        \"runtime\": {"
                  "          \"app.dll\": {}"
                  "        }"
                  "      },"
                  sprintf "      \"lib/1.4.0-%s\": {" m
                  "        \"runtime\": {"
                  "          \"lib.dll\": {"
                  sprintf "            \"assemblyVersion\": \"1.4.0-%s\"," m
                  "            \"fileVersion\": \"$(FileVersion:lib.dll)\""
                  "          }"
                  "        }"
                  "      }"
                  "    }"
                  "  },"
                  "  \"libraries\": {"
                  sprintf "    \"app/3.1.0-%s\": {" m
                  "      \"type\": \"project\""
                  "    },"
                  sprintf "    \"lib/1.4.0-%s\": {" m
                  "      \"type\": \"project\""
                  "    }"
                  "  }"
                  "}" ]
        let text = Import.depsVersionTokens "app.deps.json" m deps
        Assert.That(text, Does.Not.Contain m)
        Assert.That(text, Does.Contain "      \"app/$(Version:app.dll)\": {")
        Assert.That(text, Does.Contain "          \"lib\": \"$(Version:lib.dll)\",")
        Assert.That(text, Does.Contain "          \"Newtonsoft.Json\": \"13.0.3\"")
        Assert.That(text, Does.Contain "      \"lib/$(Version:lib.dll)\": {")
        Assert.That(text, Does.Contain "            \"assemblyVersion\": \"$(Version:lib.dll)\",")
        Assert.That(text, Does.Contain "    \"app/$(Version:app.dll)\": {")
        Assert.That(text, Does.Contain "    \"lib/$(Version:lib.dll)\": {")
        // nothing to do without the marker
        Assert.That(Import.depsVersionTokens "app.deps.json" m "{ \"a\": \"1.0.0\" }", Is.EqualTo "{ \"a\": \"1.0.0\" }")
        // the marker where no version is known
        let stray = Assert.Throws<exn>(fun () -> Import.depsVersionTokens "app.deps.json" m (sprintf "{\n  \"note\": \"built with %s\"\n}" m) |> ignore)
        Assert.That(stray.Message, Does.Contain "app.deps.json")

    [<Test>]
    member x.``a suffix is a SemVer pre-release label``() =
        for ok in [ ""; "alpha-7"; "ci.512"; "beta.3"; "0"; "ci.0"; "x-y-z"; "rc.1-eu"; "a-" ] do
            Assert.That(Locks.suffixProblem ok, Is.EqualTo None, ok)
        for bad, why in [ "ci+1", "build metadata"; "-eu", "starts with '-'"; "ci_512", "'ci_512' has a character"
                          "feature/x", "'feature/x' has a character"; "ci..1", "empty identifier"; ".ci", "empty identifier"
                          "ci.", "empty identifier"; "ci.0512", "leading zero"; "été", "has a character" ] do
            match Locks.suffixProblem bad with
            | Some message -> Assert.That(message, Does.Contain why, bad)
            | None -> Assert.Fail (sprintf "'%s' passes" bad)

    [<Test>]
    member x.``VersionToken runs msbuild with the marker; the script's own VersionSuffix fails``() =
        let options = { Import.RecordOptions.Default with PacksFrom = Import.Installed; NetFxReferenceAssemblies = Import.NetFxReferenceAssemblies.Installed; VersionToken = true }
        Assert.That(Import.recordGlobals "/r/proj" options, Is.EqualTo [ "NuGetAudit", "false"; "DisableImplicitLibraryPacksFolder", "true"; "VersionSuffix", m ])
        Assert.That(Import.recordGlobals "/r/proj" { options with VersionToken = false }, Is.EqualTo [ "NuGetAudit", "false"; "DisableImplicitLibraryPacksFolder", "true" ])
        Assert.That(Import.recordGlobals "/r/proj" { options with VersionToken = false; Properties = [ "VersionSuffix", "beta" ] }, Is.EqualTo [ "NuGetAudit", "false"; "DisableImplicitLibraryPacksFolder", "true"; "VersionSuffix", "beta" ])
        let e = Assert.Throws<exn>(fun () -> Import.recordGlobals "/r/proj" { options with Properties = [ "versionsuffix", "beta" ] } |> ignore)
        Assert.That(e.Message, Does.Contain "RecordOptions.VersionToken")


/// `Import.record` with the version as a token (`RecordOptions.VersionToken`) end to end: two
/// groups of projects with their own prefixes (`app` 3.1.0; `core` 1.4.0 from its
/// `Directory.Build.props`, two frameworks), an application whose `deps.json` names both, a
/// project that sets its version itself; built with a suffix per group
/// (`Locks.Settings.VersionSuffixes`).
[<TestFixture>]
type ``Import record version token``() =
    inherit XakeTestBase("import-record-version")

    let marker = Import.versionMarker
    let appSuffix = Var.string (name = "APP_SUFFIX") |> withDefault "alpha-7"
    let coreSuffix = Var.string (name = "CORE_SUFFIX") |> withDefault "beta-3"
    let coreVersion = Var.string (name = "CORE_VERSION") |> withDefault "7.7.7"
    let schema = {| AppSuffix = appSuffix; CoreSuffix = coreSuffix; CoreVersion = coreVersion |}
    let record = { RecordKit.recordDefault with VersionToken = true }
    let projects = [ "app/app.csproj"; "core/core.csproj"; "fixed/fixed.csproj" ]
    let suffixes = [ "app/**", recipe { let! s = appSuffix in return s }; "**", recipe { let! s = coreSuffix in return s } ]
    let dll cfg fwk name = sprintf "out/%s/%s/%s/%s.dll" cfg fwk name name

    // every fixture's folders: one test's projects are not another's (`needAll */xake.project.json`)
    let folders = [ "app"; "core"; "fixed"; "odd"; "host"; "plain"; "out"; "locks"; "obj" ]

    let fixture () =
        RecordKit.write folders
            [ "app/app.csproj",
                RecordKit.sdkProject "<TargetFramework>net8.0</TargetFramework><OutputType>Exe</OutputType><VersionPrefix>3.1.0</VersionPrefix>"
                    "<ProjectReference Include=\"../core/core.csproj\" />"
              "app/P.cs", "class P { static void Main () { System.Console.WriteLine (new Core.C ()); } }\n"
              "core/Directory.Build.props", "<Project><PropertyGroup><VersionPrefix>1.4.0</VersionPrefix></PropertyGroup></Project>\n"
              "core/core.csproj", RecordKit.sdkProject "<TargetFrameworks>netstandard2.0;net8.0</TargetFrameworks>" ""
              "core/C.cs", "namespace Core { public class C { } }\n"
              "fixed/fixed.csproj", RecordKit.sdkProject "<TargetFramework>net8.0</TargetFramework><Version>9.9.9</Version>" ""
              "fixed/F.cs", "namespace Fixed { public class C { } }\n" ]

    /// The fixture's Release outputs with `settings`, and the versions `Locks.versionOf` gives;
    /// the suffix variables in `vars` are given as `-d` (declared by the schema).
    member private x.Build (label: string) (vars: (string * string) list) (settings: Locks.Settings) =
        let versions = ResizeArray<string * string> ()
        let compile = recipe {
            let! m = matched
            let cfg = m["cfg"]
            let fwk = m["fwk"]
            let name = m["name"]
            do! Locks.compile settings (RecordKit.lockOf name cfg) fwk }
        let args = vars |> List.collect (fun (name, value) -> [ "-d"; name + "=" + value ])
        xakeArgs args { x.TestOptions with FileLog = label + ".log"; ThrowOnError = true; ScriptVars = [ "CI", "off"; "CSC_SERVER", "off" ]; FileLogLevel = Loud } {
            varschema schema
            want [ "build" ]
            rules [
                command "build" {
                    do! Locks.needAll (!! "*/xake.project.json") "Release" RecordKit.lockOf RecordKit.outOf
                    for name, fwk in [ "app", "net8.0"; "core", "net8.0"; "core", "netstandard2.0"; "fixed", "net8.0" ] do
                        let! v = Locks.versionOf settings (RecordKit.lockOf name "Release") fwk
                        versions.Add ((name + "|" + fwk), v) }
                "out/(cfg:*)/(fwk:*)/(name:*)/*.dll" ..> compile ]
        }
        Map.ofSeq versions

    [<Test>]
    member x.``the version is a token in the lock and the deps.json; the build stamps a suffix per group``() =
        fixture ()
        let lockText name = File.ReadAllText (RecordKit.lockOf name "Release")
        let depsFile = "locks/app/Release.files/net8.0/app/app.deps.json"
        RecordKit.import x.TestOptions "import-1" record projects |> ignore
        let app, core, fixedLock = lockText "app", lockText "core", lockText "fixed"
        for text in [ app; core; fixedLock ] do Assert.That(text, Does.Not.Contain marker)
        // in a git checkout the SDK appends the commit (`+$(SourceRevisionId)`)
        Assert.That(app, Does.Contain "AssemblyInformationalVersionAttribute(\\\"$(Version)")
        Assert.That(app, Does.Contain "AssemblyVersionAttribute(\\\"3.1.0.0\\\")")
        Assert.That(app, Does.Contain "AssemblyFileVersionAttribute(\\\"3.1.0.0\\\")")
        Assert.That(app, Does.Contain "\"Version\": \"$(Version)\"")
        Assert.That(app, Does.Contain "\"VersionPrefix\": \"3.1.0\"")
        Assert.That(core, Does.Contain "\"VersionPrefix\": \"1.4.0\"")
        Assert.That(core, Does.Contain "AssemblyVersionAttribute(\\\"1.4.0.0\\\")")
        // the project that sets its version: a literal, as without the option
        Assert.That(fixedLock, Does.Contain "\"Version\": \"9.9.9\"")
        Assert.That(fixedLock, Does.Not.Contain "VersionPrefix")
        let deps = File.ReadAllText depsFile
        Assert.That(deps, Does.Not.Contain marker)
        Assert.That(deps, Does.Contain "\"app/$(Version:app.dll)\"")
        Assert.That(deps, Does.Contain "\"core/$(Version:core.dll)\"")
        Assert.That(deps, Does.Contain "\"core\": \"$(Version:core.dll)\"")

        // recorded again: the same locks
        RecordKit.import x.TestOptions "import-2" record projects |> ignore
        Assert.That(lockText "app", Is.EqualTo app)
        Assert.That(lockText "core", Is.EqualTo core)
        Assert.That(lockText "fixed", Is.EqualTo fixedLock)
        Assert.That(File.ReadAllText depsFile, Is.EqualTo deps)

        let settings = { Locks.Settings.Default with VersionSuffixes = suffixes }
        let product path = Apps.informationalVersion (Path.GetFullPath path) |> Option.defaultValue ""
        let versions = x.Build "build-1" [] settings
        Assert.That(product (dll "Release" "net8.0" "app"), Is.EqualTo "3.1.0-alpha-7")
        Assert.That(product (dll "Release" "net8.0" "core"), Is.EqualTo "1.4.0-beta-3")
        Assert.That(product (dll "Release" "netstandard2.0" "core"), Is.EqualTo "1.4.0-beta-3")
        Assert.That(product (dll "Release" "net8.0" "fixed"), Is.EqualTo "9.9.9")
        Assert.That(Reflection.AssemblyName.GetAssemblyName(Path.GetFullPath (dll "Release" "net8.0" "app")).Version, Is.EqualTo (Version "3.1.0.0"))
        Assert.That(Diagnostics.FileVersionInfo.GetVersionInfo(Path.GetFullPath (dll "Release" "net8.0" "app")).FileVersion, Is.EqualTo "3.1.0.0")
        let written = File.ReadAllText "out/Release/net8.0/app/app.deps.json"
        Assert.That(written, Does.Contain "\"app/3.1.0-alpha-7\"")
        Assert.That(written, Does.Contain "\"core/1.4.0-beta-3\"")
        Assert.That(written, Does.Contain "\"core\": \"1.4.0-beta-3\"")
        Assert.That(written, Does.Not.Contain "$(")
        Assert.That(versions, Is.EqualTo (Map.ofList [ "app|net8.0", "3.1.0-alpha-7"; "core|net8.0", "1.4.0-beta-3"; "core|netstandard2.0", "1.4.0-beta-3"; "fixed|net8.0", "9.9.9" ]))

        // the same suffixes: nothing compiled; a new suffix of one group: that group's assemblies only
        let stamp (path: string) = File.GetLastWriteTimeUtc path
        let before = [ for d in [ dll "Release" "net8.0" "app"; dll "Release" "net8.0" "core"; dll "Release" "net8.0" "fixed" ] -> d, stamp d ]
        x.Build "build-2" [] settings |> ignore
        for d, t in before do Assert.That(stamp d, Is.EqualTo t, d + " unchanged")
        let versions = x.Build "build-3" [ "APP_SUFFIX", "alpha-8" ] settings
        Assert.That(product (dll "Release" "net8.0" "app"), Is.EqualTo "3.1.0-alpha-8")
        Assert.That(versions.["app|net8.0"], Is.EqualTo "3.1.0-alpha-8")
        Assert.That(stamp (dll "Release" "net8.0" "core"), Is.EqualTo (snd before.[1]), "core unchanged")
        Assert.That(stamp (dll "Release" "net8.0" "fixed"), Is.EqualTo (snd before.[2]), "fixed unchanged")
        Assert.That(File.ReadAllText "out/Release/net8.0/app/app.deps.json", Does.Contain "\"app/3.1.0-alpha-8\"")

        // a new suffix of core: core and the application that references it, whose deps.json
        // names core's new version; fixed unchanged
        let before = [ for d in [ dll "Release" "net8.0" "app"; dll "Release" "net8.0" "core"; dll "Release" "net8.0" "fixed" ] -> d, stamp d ]
        let vars = [ "APP_SUFFIX", "alpha-8"; "CORE_SUFFIX", "beta-4" ]
        let versions = x.Build "build-4" vars settings
        Assert.That(product (dll "Release" "net8.0" "core"), Is.EqualTo "1.4.0-beta-4")
        Assert.That(product (dll "Release" "netstandard2.0" "core"), Is.EqualTo "1.4.0-beta-4")
        Assert.That(product (dll "Release" "net8.0" "app"), Is.EqualTo "3.1.0-alpha-8")
        Assert.That(versions.["core|net8.0"], Is.EqualTo "1.4.0-beta-4")
        Assert.That(stamp (dll "Release" "net8.0" "core"), Is.Not.EqualTo (snd before.[1]), "core rebuilt")
        Assert.That(stamp (dll "Release" "net8.0" "app"), Is.Not.EqualTo (snd before.[0]), "app rebuilt")
        Assert.That(stamp (dll "Release" "net8.0" "fixed"), Is.EqualTo (snd before.[2]), "fixed unchanged")
        let written = File.ReadAllText "out/Release/net8.0/app/app.deps.json"
        Assert.That(written, Does.Contain "\"core/1.4.0-beta-4\"")
        Assert.That(written, Does.Contain "\"core\": \"1.4.0-beta-4\"")
        Assert.That(written, Does.Not.Contain "beta-3")

        // a mask of Versions wins over VersionSuffixes: the whole version for core (the masks
        // are no dependency, so from clean outputs)
        Directory.Delete ("out", true)
        let versions = x.Build "build-versions" vars { settings with Versions = [ "core/**", coreVersion ] }
        Assert.That(product (dll "Release" "net8.0" "core"), Is.EqualTo "7.7.7")
        Assert.That(product (dll "Release" "net8.0" "app"), Is.EqualTo "3.1.0-alpha-8")
        Assert.That(versions.["core|netstandard2.0"], Is.EqualTo "7.7.7")
        Assert.That(File.ReadAllText "out/Release/net8.0/app/app.deps.json", Does.Contain "\"core/7.7.7\"")

        // a suffix that is not a SemVer pre-release label fails the build, naming the mask
        let e = Assert.Throws<XakeException>(fun () -> x.Build "build-metadata" [ "CORE_SUFFIX", "ci+1" ] settings |> ignore)
        Assert.That(e.Data0, Does.Contain "the version suffix 'ci+1'")
        Assert.That(e.Data0, Does.Contain "mask '**'")
        Assert.That(e.Data0, Does.Contain "build metadata")

        // an empty suffix: the prefix alone
        Directory.Delete ("out", true)
        let versions = x.Build "build-empty" [] { settings with VersionSuffixes = [ "**", recipe { return "" } ] }
        Assert.That(product (dll "Release" "net8.0" "app"), Is.EqualTo "3.1.0")
        Assert.That(versions.["core|net8.0"], Is.EqualTo "1.4.0")

        // no mask for a tokenized lock: the build fails, naming the masks
        Directory.Delete ("out", true)
        let e = Assert.Throws<XakeException>(fun () -> x.Build "build-none" [] Locks.Settings.Default |> ignore)
        Assert.That(e.Data0, Does.Contain "needs a version")

        // a new prefix is a new import: the lock is stale, as without the token
        let entries () = (Lock.read (Roots.builtin (Directory.GetCurrentDirectory ())) (RecordKit.lockOf "core" "Release")).Entries
        Assert.That(entries () |> List.collect Locks.staleOf, Is.Empty)
        File.WriteAllText ("core/Directory.Build.props", "<Project><PropertyGroup><VersionPrefix>1.5.0</VersionPrefix></PropertyGroup></Project>\n")
        Assert.That(entries () |> List.collect Locks.staleOf |> List.map Path.GetFileName |> List.distinct, Is.EqualTo [ "Directory.Build.props" ])

    /// A referenced project with `GenerateAssemblyInfo=false` (no `InformationalVersion` in its
    /// file): the application's `deps.json` takes its version from its lock (`Settings.LockOf`).
    [<Test>]
    member x.``a referenced project without an InformationalVersion: deps.json takes its version from the lock``() =
        RecordKit.write folders
            [ "host/host.csproj",
                RecordKit.sdkProject "<TargetFramework>net8.0</TargetFramework><OutputType>Exe</OutputType><VersionPrefix>3.0.0</VersionPrefix>"
                    "<ProjectReference Include=\"../plain/plain.csproj\" />"
              "host/P.cs", "class P { static void Main () { System.Console.WriteLine (new Plain.C ()); } }\n"
              "plain/plain.csproj",
                RecordKit.sdkProject "<TargetFramework>net8.0</TargetFramework><VersionPrefix>2.2.0</VersionPrefix><GenerateAssemblyInfo>false</GenerateAssemblyInfo>" ""
              "plain/C.cs", "namespace Plain { public class C { } }\n" ]
        RecordKit.import x.TestOptions "import-plain" record [ "host/host.csproj"; "plain/plain.csproj" ] |> ignore
        Assert.That(File.ReadAllText (RecordKit.lockOf "plain" "Release"), Does.Contain "\"VersionPrefix\": \"2.2.0\"")
        let settings = { Locks.Settings.Default with VersionSuffixes = [ "**", recipe { let! s = getVar "CORE_SUFFIX" in return Option.defaultValue "" s } ] }
        let build label suffix settings = RecordKit.buildWith { x.TestOptions with ScriptVars = [ "CORE_SUFFIX", suffix ] } label "Release" settings
        let deps = "out/Release/net8.0/host/host.deps.json"

        build "build-plain-1" "ci.1" settings
        Assert.That(Apps.informationalVersion (Path.GetFullPath "out/Release/net8.0/plain/plain.dll"), Is.EqualTo None)
        let written = File.ReadAllText deps
        Assert.That(written, Does.Contain "\"plain/2.2.0-ci.1\"")
        Assert.That(written, Does.Contain "\"plain\": \"2.2.0-ci.1\"")
        Assert.That(written, Does.Contain "\"host/3.0.0-ci.1\"")
        Assert.That(written, Does.Not.Contain "$(")

        // another suffix: another deps.json
        build "build-plain-2" "ci.2" settings
        Assert.That(File.ReadAllText deps, Does.Contain "\"plain/2.2.0-ci.2\"")

        // no lock where `LockOf` says, no attribute in the file: the build fails, naming both
        Directory.Delete ("out", true)
        let e = Assert.Throws<XakeException>(fun () ->
            build "build-plain-nolock" "ci.1" { settings with LockOf = fun name cfg -> sprintf "elsewhere/%s/%s.json" name cfg })
        Assert.That(e.Data0, Does.Contain "'host' (net8.0): the deps.json needs the version of 'plain.dll' and has none: there is no lock")
        Assert.That(e.Data0, Does.Contain "elsewhere/plain/Release.json")
        Assert.That(e.Data0, Does.Contain "has no InformationalVersion")

    [<Test>]
    member x.``a version made from VersionSuffix alone fails the import, naming the file``() =
        RecordKit.write folders
            [ "odd/odd.csproj",
                RecordKit.sdkProject "<TargetFramework>net8.0</TargetFramework>"
                    "<AssemblyAttribute Include=\"System.Reflection.AssemblyMetadataAttribute\"><_Parameter1>Suffix</_Parameter1><_Parameter2>$(VersionSuffix)</_Parameter2></AssemblyAttribute>"
              "odd/O.cs", "namespace Odd { public class C { } }\n" ]
        let e = Assert.Throws<XakeException>(fun () -> RecordKit.import x.TestOptions "import-odd" record [ "odd/odd.csproj" ] |> ignore)
        Assert.That(e.Data0, Does.Contain "odd.AssemblyInfo.cs")
        Assert.That(e.Data0, Does.Contain marker)




/// The hermetic side of a satellite assembly's compile: the switches `Locks.satellite` takes from
/// a lock's main compile (`Xake.Dotnet.Satellite.options`), the default inputs, the
/// invariant-globalization check of the import. Pure: no msbuild.
[<TestFixture>]
type ``Satellite composition``() =

    [<Test>]
    member x.``the switches are the main compile's SDK 10's target passes on``() =
        let main =
            [ "/noconfig"; "/unsafe-"; "/checked-"; "/nowarn:1701,1702"; "/fullpaths"; "/nostdlib+"; "/errorreport:prompt"; "/warn:8"
              "/define:TRACE;RELEASE"; "/highentropyva+"; "/keyfile:/r/key.snk"; "/publicsign+"; "/reference:/r/a.dll"; "/debug+"; "/debug:portable"
              "/filealign:512"; "/optimize+"; "/target:library"; "/warnaserror+:NU1605,SYSLIB0011"; "/utf8output"; "/deterministic+"
              "/langversion:12.0"; "/analyzer:/r/g.dll"; "/pathmap:/r=/_/"; "/features:strict"; "/r/A.cs" ]
        Assert.That(Satellite.options main,
                    Is.EqualTo [ "/noconfig"; "/nostdlib+"; "/warn:8"; "/keyfile:/r/key.snk"; "/publicsign+"; "/optimize+"
                                 "/warnaserror+:NU1605,SYSLIB0011"; "/deterministic+"; "/pathmap:/r=/_/"; "/features:strict"; "/target:library" ])
        // a bare `/warnaserror+` stays out, and nothing makes a `/nowarn`
        Assert.That(Satellite.options [ "/delaysign+"; "/warnaserror+" ], Is.EqualTo [ "/noconfig"; "/delaysign+"; "/target:library" ])

    [<Test>]
    member x.``the default inputs are none, and a missing neutral resource warns``() =
        Assert.That(SatelliteInputs.Default.Resources, Is.Empty)
        Assert.That(SatelliteInputs.Default.Attributes, Is.Empty)
        Assert.That(SatelliteInputs.Default.NeutralCheck, Is.EqualTo NeutralCheck.Warn)

    [<Test>]
    member x.``a second extension shaped like a culture is suspect under invariant globalization``() =
        Assert.That(Import.cultureSuspects [ "Strings.resx"; "Strings.ja.resx"; "res/Logo.zh-CN.png"; "App.Designer.resx"; "a.b.c.resx"; "Data.json" ],
                    Is.EqualTo [ "Strings.ja.resx"; "res/Logo.zh-CN.png" ])


/// `Import.record` of a C# library with culture-specific resources: the entry records its
/// cultures (`Recorded.Satellites`), and `Locks.satellite` composes the satellites from them.
[<TestFixture>]
type ``Import record satellites``() =
    inherit XakeTestBase("import-record-satellites")

    let fixture () =
        RecordKit.write [ "lib"; "hand"; "out"; "locks"; "obj" ]
            [ "hand/hand.csproj",
                RecordKit.sdkProject "<TargetFramework>net8.0</TargetFramework><GenerateAssemblyInfo>false</GenerateAssemblyInfo><Deterministic>true</Deterministic>" ""
              "hand/AssemblyInfo.cs",
                "[assembly: System.Reflection.AssemblyVersion(\"2.0.0.0\")]\n[assembly: System.Reflection.AssemblyCompany(\"Hand\")]\n[assembly: System.Reflection.AssemblyDescription(\"by hand\")]\n"
              "hand/Strings.resx", RecordKit.resx [ "Hello", "Hello" ]
              "hand/Strings.ja.resx", RecordKit.resx [ "Hello", "Konnichiwa" ]
              "lib/lib.csproj",
                RecordKit.sdkProject
                    "<TargetFramework>net8.0</TargetFramework><Version>1.2.3</Version><Company>Co</Company><Product>P</Product><Deterministic>true</Deterministic>"
                    "<EmbeddedResource Include=\"Logo.fr.txt\" />"
              "lib/C.cs", "namespace Lib { public class C { } }\n"
              "lib/Strings.resx", RecordKit.resx [ "Hello", "Hello" ]
              "lib/Strings.ja.resx", RecordKit.resx [ "Hello", "Konnichiwa" ]
              "lib/Strings.zh-CN.resx", RecordKit.resx [ "Hello", "Nihao" ]
              "lib/Logo.fr.txt", "logo\n" ]

    [<Test>]
    member x.``the culture resources are recorded as the lock's satellites, the cultures only``() =
        fixture ()
        RecordKit.import x.TestOptions "import-sat" RecordKit.recordDefault [ "lib/lib.csproj" ] |> ignore
        let doc = Lock.read (Roots.builtin (Directory.GetCurrentDirectory ())) (RecordKit.lockOf "lib" "Release")
        let entry = doc.Entries.Head
        let s = entry.Recorded.Value.Satellites.Value
        Assert.That(s.Cultures |> List.map fst, Is.EquivalentTo [ "fr"; "ja"; "zh-CN" ])
        let ja = s.Cultures |> List.find (fst >> (=) "ja") |> snd
        Assert.That(ja |> List.map (fun r -> Path.GetFileName r.File, r.Name), Is.EqualTo [ "Strings.ja.resx", "lib.Strings.ja.resources" ])
        Assert.That(ja.Head.Compiled, Does.EndWith "/lib.Strings.ja.resources")
        Assert.That(ja.Head.Compiled, Does.Not.Contain "xake-record")
        let fr = s.Cultures |> List.find (fst >> (=) "fr") |> snd
        Assert.That(fr |> List.map (fun r -> Path.GetFileName r.File, r.Compiled), Is.EqualTo [ "Logo.fr.txt", "" ])
        // msbuild names a culture's non-resx file without its culture
        Assert.That(fr.Head.Name, Is.EqualTo "lib.Logo.txt")
        // the main assembly keeps its neutral resource only
        Assert.That(entry.Compilation.Resources |> List.map (fst >> Path.GetFileName), Is.EqualTo [ "Strings.resx" ])
        // nothing of the satellite's compile: it is composed at build time
        let text = File.ReadAllText (RecordKit.lockOf "lib" "Release")
        Assert.That(text, Does.Match "\"Satellites\": \\{\\n\\s*\"Cultures\": \\{")
        Assert.That(text, Does.Not.Contain "\"Attributes\"")

    /// Builds `names`' assemblies and their satellites from the locks (`Locks.compile`,
    /// `Locks.satellite`, `Locks.satellitesOf`).
    member private x.BuildSatellites (label: string) (names: string list) =
        let settings = Locks.Settings.Default
        let matches = recipe {
            let! m = matched
            let cfg = m["cfg"]
            let fwk = m["fwk"]
            let name = m["name"]
            return cfg, fwk, name }
        RecordKit.run x.TestOptions label
            [ command "build" {
                let! sats =
                    names
                    |> List.map (fun n -> Locks.satellitesOf settings (RecordKit.lockOf n "Release") "net8.0" (RecordKit.outOf "Release" "net8.0" n))
                    |> List.fold (fun (acc: Recipe<ExecContext, string list>) r ->
                        recipe {
                            let! a = acc
                            let! b = r
                            return a @ b }) (recipe { return [] })
                do! need sats }
              "out/(cfg:*)/(fwk:*)/(name:*)/*.dll" ..> recipe {
                let! cfg, fwk, name = matches
                do! Locks.compile settings (RecordKit.lockOf name cfg) fwk }
              "out/(cfg:*)/(fwk:*)/(name:*)/(culture:*)/*.resources.dll" ..> recipe {
                let! cfg, fwk, name = matches
                do! Locks.satellite settings (RecordKit.lockOf name cfg) fwk SatelliteInputs.Default } ]
            [ "build" ]

    [<Test>]
    member x.``a satellite built from the lock is msbuild's, byte for byte``() =
        fixture ()
        RecordKit.import x.TestOptions "import-sat-build" RecordKit.recordDefault [ "lib/lib.csproj"; "hand/hand.csproj" ] |> ignore
        x.BuildSatellites "build-sat" [ "lib"; "hand" ]
        // only on request: the satellites are there, and nothing else asked for them
        let built = [ for c in [ "fr"; "ja"; "zh-CN" ] -> sprintf "out/Release/net8.0/lib/%s/lib.resources.dll" c ] @ [ "out/Release/net8.0/hand/ja/hand.resources.dll" ]
        for f in built do Assert.That(File.Exists f, f)
        RecordKit.runDotnet "lib" [ "build"; "-c"; "Release"; "-nologo"; "-v:q" ]
        RecordKit.runDotnet "hand" [ "build"; "-c"; "Release"; "-nologo"; "-v:q" ]
        // generated attributes
        for c in [ "fr"; "ja"; "zh-CN" ] do
            Assert.That(File.ReadAllBytes (sprintf "out/Release/net8.0/lib/%s/lib.resources.dll" c),
                        Is.EqualTo (File.ReadAllBytes (sprintf "lib/obj/Release/net8.0/%s/lib.resources.dll" c)), c)
        // hand-written attributes, read from the assembly built from the lock
        Assert.That(File.ReadAllBytes "out/Release/net8.0/hand/ja/hand.resources.dll",
                    Is.EqualTo (File.ReadAllBytes "hand/obj/Release/net8.0/ja/hand.resources.dll"))
        let name = Reflection.AssemblyName.GetAssemblyName (Path.GetFullPath "out/Release/net8.0/hand/ja/hand.resources.dll")
        Assert.That((name.CultureName, string name.Version), Is.EqualTo (("ja", "2.0.0.0")))
        // packed from a nuspec, one wildcard per culture folder, and listed by the SBOM
        File.WriteAllText ("lib.nuspec",
            "<?xml version=\"1.0\"?>\n<package><metadata><id>Lib</id><version>1.2.3</version><authors>a</authors><description>d</description></metadata>\n<files>\n"
            + ([ "fr"; "ja"; "zh-CN" ] |> List.map (fun c -> sprintf "  <file src=\"out/Release/net8.0/lib/%s/*.resources.dll\" target=\"lib/net8.0/%s\" />\n" c c) |> String.concat "")
            + "</files>\n</package>\n")
        Pack.fromNuspec "Lib.1.2.3.nupkg" "lib.nuspec" Map.empty (Pack.libOf "lib" [ "net8.0", "out/Release/net8.0/lib" ]) Pack.Options.Default
        use zip = IO.Compression.ZipFile.OpenRead "Lib.1.2.3.nupkg"
        let packed = [ for e in zip.Entries do if e.FullName.StartsWith "lib/" then yield e.FullName ] |> List.sort
        Assert.That(packed, Is.EqualTo [ "lib/net8.0/fr/lib.resources.dll"; "lib/net8.0/ja/lib.resources.dll"; "lib/net8.0/lib.dll"; "lib/net8.0/zh-CN/lib.resources.dll" ])
        use packedJa = (zip.GetEntry "lib/net8.0/ja/lib.resources.dll").Open ()
        use copy = new MemoryStream ()
        packedJa.CopyTo copy
        Assert.That(copy.ToArray (), Is.EqualTo (File.ReadAllBytes "out/Release/net8.0/lib/ja/lib.resources.dll"))
        let bom = Sbom.forPackageScoped (Path.GetFullPath "Lib.1.2.3.nupkg") "net8.0" []
        let listed = bom.Root.Components |> List.map (fun c -> c.Properties |> List.find (fun p -> p.Name = "xake:nuget:path") |> fun p -> p.Value)
        Assert.That(listed, Is.SupersetOf [ "lib/net8.0/fr/lib.resources.dll"; "lib/net8.0/ja/lib.resources.dll"; "lib/net8.0/zh-CN/lib.resources.dll" ])
        // a second build does nothing
        let before = File.GetLastWriteTimeUtc "out/Release/net8.0/lib/ja/lib.resources.dll"
        x.BuildSatellites "build-sat-again" [ "lib"; "hand" ]
        Assert.That(File.GetLastWriteTimeUtc "out/Release/net8.0/lib/ja/lib.resources.dll", Is.EqualTo before)

    [<Test>]
    member x.``a 4.3.0 preview's lock builds as it is; a culture folder spelled otherwise fails``() =
        fixture ()
        RecordKit.import x.TestOptions "import-sat-preview" RecordKit.recordDefault [ "lib/lib.csproj" ] |> ignore
        // what a preview wrote beside `Cultures`: ignored (an attribute it names would show)
        let lockPath = RecordKit.lockOf "lib" "Release"
        let text = File.ReadAllText lockPath
        let preview =
            Text.RegularExpressions.Regex("\"Satellites\": \\{\\n").Replace (text,
                "\"Satellites\": {\n\"Options\": [ \"/noconfig\", \"/nowarn:CS1591\", \"/target:library\" ],\n\"References\": [ \"mscorlib\", \"netstandard\", \"System.Runtime\" ],\n"
                + "\"Attributes\": [ \"System.Reflection.AssemblyCompanyAttribute(\\\"Preview\\\")\", \"System.Reflection.AssemblyVersionAttribute(\\\"$(Version)\\\")\" ],\n", 1)
        Assert.That(preview, Does.Contain "\"Attributes\"")
        File.WriteAllText (lockPath, preview)
        x.BuildSatellites "build-sat-preview" [ "lib" ]
        RecordKit.runDotnet "lib" [ "build"; "-c"; "Release"; "-nologo"; "-v:q" ]
        for c in [ "fr"; "ja"; "zh-CN" ] do
            Assert.That(File.ReadAllBytes (sprintf "out/Release/net8.0/lib/%s/lib.resources.dll" c),
                        Is.EqualTo (File.ReadAllBytes (sprintf "lib/obj/Release/net8.0/%s/lib.resources.dll" c)), c)
        // the culture as .NET spells it, never another case (the runtime probes `zh-CN/`)
        let e =
            Assert.Throws<XakeException>(fun () ->
                RecordKit.run x.TestOptions "build-sat-case"
                    [ command "build" { do! need [ "out/Release/net8.0/lib/zh-cn/lib.resources.dll" ] }
                      "out/(cfg:*)/(fwk:*)/(name:*)/(culture:*)/*.resources.dll" ..> recipe {
                        let! m = matched
                        let fwk = m["fwk"]
                        do! Locks.satellite Locks.Settings.Default lockPath fwk SatelliteInputs.Default } ]
                    [ "build" ])
        Assert.That(e.Data0, Does.Contain "is spelled 'zh-CN' by .NET")


/// A load context that reads an assembly and its satellites (`<dir>/<culture>/<name>.dll`) from
/// their bytes: nothing is cached by path, so two tests that build the same paths see their own.
type BytesContext (dir: string) =
    inherit Runtime.Loader.AssemblyLoadContext (true)
    member this.LoadMain (path: string) = this.LoadFromStream (new MemoryStream (File.ReadAllBytes path))
    override this.Load (name: Reflection.AssemblyName) =
        let satellite = Path.Combine (dir, (if isNull name.CultureName then "" else name.CultureName), name.Name + ".dll")
        if not (String.IsNullOrEmpty name.CultureName) && File.Exists satellite then this.LoadFromStream (new MemoryStream (File.ReadAllBytes satellite))
        else null

/// The groups of a satellite target (the typed rule in the tests).
type SatelliteG = { cfg: string; fwk: string; name: string; culture: string; asm: string }

/// `Locks.satellite` with `SatelliteInputs`: translations kept outside the project (resource
/// sets), for an entry that records none or merging with a culture it records, on SDK 8 and 10;
/// the checks of the neutral names, the key and the token.
[<TestFixture>]
type ``Satellites from external translations``() =
    inherit XakeTestBase("satellites-external")

    let frameworks = [ "net472"; "netstandard2.0"; "net8.0" ]

    let csproj (signing: string) (extra: string) =
        RecordKit.sdkProject
            ("<TargetFrameworks>net472;netstandard2.0;net8.0</TargetFrameworks><Version>1.2.3-beta.1</Version><Company>Co</Company><Deterministic>true</Deterministic>"
             + signing)
            extra

    let signed = "<SignAssembly>true</SignAssembly><AssemblyOriginatorKeyFile>../key.snk</AssemblyOriginatorKeyFile>"

    let writeKey (path: string) =
        use rsa = Security.Cryptography.RSA.Create 1024
        File.WriteAllBytes (path, StrongName.writeSnk (rsa.ExportParameters true))

    /// The library without culture resources, its translation outside it, and a copy with the
    /// translation as its own `Strings.ja.resx` (what `dotnet build` is compared with).
    let fixture (sdk: string) =
        RecordKit.write [ "lib"; "copy"; "other"; "plain"; "translations"; "out"; "task"; "locks"; "obj" ]
            [ "global.json", sprintf "{ \"sdk\": { \"version\": \"%s.100\", \"rollForward\": \"latestFeature\" } }\n" sdk
              "lib/lib.csproj", csproj signed ""
              "lib/C.cs", "namespace Lib { public class C { } }\n"
              "lib/Strings.resx", RecordKit.resx [ "Hello", "Hello" ]
              "translations/ja/Strings.resx", RecordKit.resx [ "Hello", "Konnichiwa" ]
              "copy/lib/lib.csproj", csproj signed ""
              "copy/lib/C.cs", "namespace Lib { public class C { } }\n"
              "copy/lib/Strings.resx", RecordKit.resx [ "Hello", "Hello" ]
              "copy/lib/Strings.ja.resx", RecordKit.resx [ "Hello", "Konnichiwa" ] ]
        writeKey "key.snk"
        File.Copy ("key.snk", "copy/key.snk", true)

    /// The translations of `culture` as one resource set.
    let translations (culture: string) =
        { SatelliteInputs.Default with Resources = [ resourceset { prefix "lib"; basedir $"translations/{culture}"; includes "**/*" } ] }

    /// The `ja` satellites of `fwks` built by `Locks.satellite` with the inputs `inputs culture`;
    /// the assembly from the lock, or copied from `placed` (an assembly placed, not built).
    member private x.Build (label: string) (fwks: string list) (placed: string option) (inputs: string -> SatelliteInputs) =
        let settings = Locks.Settings.Default
        let matches = recipe {
            let! m = matched
            let cfg = m["cfg"]
            let fwk = m["fwk"]
            let name = m["name"]
            return cfg, fwk, name }
        RecordKit.run x.TestOptions label
            [ command "build" { do! need [ for f in fwks -> RecordKit.outOf "Release" f "lib" + "/ja/lib.resources.dll" ] }
              "out/(cfg:*)/(fwk:*)/(name:*)/*.dll" ..> recipe {
                let! cfg, fwk, name = matches
                match placed with
                | Some file ->
                    let! target = getTargetFile ()
                    Directory.CreateDirectory (Path.GetDirectoryName (File.getSysFileName target)) |> ignore
                    File.Copy (file, File.getSysFileName target, true)
                | None -> do! Locks.compile settings (RecordKit.lockOf name cfg) fwk }
              "out/(cfg:*)/(fwk:*)/(name:*)/(culture:*)/*.resources.dll" ..> recipe {
                let! cfg, fwk, name = matches
                let! m = matched
                let culture = m["culture"]
                do! Locks.satellite settings (RecordKit.lockOf name cfg) fwk (inputs culture) } ]
            [ "build" ]

    [<TestCase("8.0")>]
    [<TestCase("10.0")>]
    member x.``a satellite from an external translation is dotnet build's, byte for byte``(sdk: string) =
        let installed = Process.Start (ProcessStartInfo ("dotnet", "--list-sdks", RedirectStandardOutput = true)) |> fun p -> p.StandardOutput.ReadToEnd ()
        if not (installed.Split '\n' |> Array.exists (fun l -> l.StartsWith (sdk + "."))) then Assert.Ignore (sprintf "no SDK %s here" sdk)
        fixture sdk
        // `dotnet test` hands its own SDK's msbuild to the test host; the fixture's SDK is the one
        // global.json picks, as for a script run by `dotnet fsi`
        let hostMsbuild = [ "MSBuildSDKsPath"; "MSBuildExtensionsPath"; "MSBUILD_EXE_PATH"; "MSBuildLoadMicrosoftTargetsReadOnly" ]
        let saved = hostMsbuild |> List.map (fun n -> n, Environment.GetEnvironmentVariable n)
        for n in hostMsbuild do Environment.SetEnvironmentVariable (n, null)
        try x.CheckExternal sdk
        finally for n, v in saved do Environment.SetEnvironmentVariable (n, v)

    member private x.CheckExternal (sdk: string) =
        RecordKit.import x.TestOptions "import-ext" RecordKit.recordDefault [ "lib/lib.csproj" ] |> ignore
        // a lock without culture resources: no satellites
        Assert.That(File.ReadAllText (RecordKit.lockOf "lib" "Release"), Does.Not.Contain "\"Satellites\"")
        // recorded, and so compiled, by the SDK of the case
        Assert.That(File.ReadAllText (RecordKit.lockOf "lib" "Release"), Does.Contain (sprintf "\"Sdk\": \"%s." sdk))
        x.Build "build-ext" frameworks None translations
        RecordKit.runDotnet "copy/lib" [ "build"; "-c"; "Release"; "-nologo"; "-v:q" ]
        for fwk in frameworks do
            let ours = sprintf "out/Release/%s/lib/ja/lib.resources.dll" fwk
            // SDK 8 hands its satellite every reference, SDK 10's recipe three of them: csc writes
            // the same image (decision 20)
            Assert.That(File.ReadAllBytes ours, Is.EqualTo (File.ReadAllBytes (sprintf "copy/lib/obj/Release/%s/ja/lib.resources.dll" fwk)), sprintf "SDK %s, %s" sdk fwk)
            let main = Reflection.AssemblyName.GetAssemblyName (Path.GetFullPath (sprintf "out/Release/%s/lib/lib.dll" fwk))
            let sat = Reflection.AssemblyName.GetAssemblyName (Path.GetFullPath ours)
            Assert.That((sat.Version, sat.CultureName, sat.GetPublicKeyToken ()), Is.EqualTo ((main.Version, "ja", main.GetPublicKeyToken ())), fwk)
            Assert.That(main.GetPublicKeyToken (), Is.Not.Empty)
        // `satellite { }` (no lock) over the same assembly and translations: the same satellite
        RecordKit.run x.TestOptions "task-ext"
            [ command "build" { do! need [ for f in frameworks -> sprintf "task/%s/ja/lib.resources.dll" f ] }
              "task/(fwk:*)/(culture:*)/lib.resources.dll" ..> recipe {
                let! m = matched
                let fwk = m["fwk"]
                let culture = m["culture"]
                do! satellite {
                        template (sprintf "out/Release/%s/lib/lib.dll" fwk)
                        keyfile "key.snk"
                        resources (resourceset { prefix "lib"; basedir $"translations/{culture}"; includes "**/*" }) } } ]
            [ "build" ]
        for fwk in frameworks do
            Assert.That(File.ReadAllBytes (sprintf "task/%s/ja/lib.resources.dll" fwk),
                        Is.EqualTo (File.ReadAllBytes (sprintf "out/Release/%s/lib/ja/lib.resources.dll" fwk)), sprintf "satellite { }, SDK %s, %s" sdk fwk)
        // the translation as ResourceManager finds it, beside the assembly in a load context of its
        // own that reads the files' bytes (another test case builds the same paths)
        for fwk in [ "netstandard2.0"; "net8.0" ] do
            let context = BytesContext (Path.GetFullPath (sprintf "out/Release/%s/lib" fwk))
            try
                let asm = context.LoadMain (sprintf "out/Release/%s/lib/lib.dll" fwk)
                let manager = Resources.ResourceManager ("lib.Strings", asm)
                Assert.That(manager.GetString ("Hello", Globalization.CultureInfo "ja"), Is.EqualTo "Konnichiwa", fwk)
            finally context.Unload ()
        // an edited translation rebuilds the satellite
        let before = File.ReadAllBytes "out/Release/net8.0/lib/ja/lib.resources.dll"
        File.WriteAllText ("translations/ja/Strings.resx", RecordKit.resx [ "Hello", "Konnichiwa!" ])
        x.Build "build-ext-edited" frameworks None translations
        Assert.That(File.ReadAllBytes "out/Release/net8.0/lib/ja/lib.resources.dll", Is.Not.EqualTo before)

    [<Test>]
    member x.``a resource set names the files of a folder, and an added one rebuilds; none fails``() =
        fixture "10.0"
        RecordKit.import x.TestOptions "import-set" RecordKit.recordDefault [ "lib/lib.csproj" ] |> ignore
        let satellite = Xake.Typed.Target<SatelliteG> "out/(cfg:*)/(fwk:*)/(name:*)/(culture:*)/(asm:*).resources.dll"
        let build label =
            RecordKit.run x.TestOptions label
                [ command "build" { do! need [ satellite.Format { cfg = "Release"; fwk = "net8.0"; name = "lib"; culture = "ja"; asm = "lib" } ] }
                  "out/(cfg:*)/(fwk:*)/(name:*)/*.dll" ..> recipe {
                    let! m = matched
                    let cfg = m["cfg"]
                    let fwk = m["fwk"]
                    let name = m["name"]
                    do! Locks.compile Locks.Settings.Default (RecordKit.lockOf name cfg) fwk }
                  satellite.Rule (fun m ->
                    Locks.satellite Locks.Settings.Default (RecordKit.lockOf m.name m.cfg) m.fwk
                        { SatelliteInputs.Default with
                            Resources = [ resourceset { prefix "lib"; basedir $"translations/{m.culture}"; includes "**/*.resx" } ] }) ]
                [ "build" ]
        build "build-set"
        let resources () = let _, _, r = RecordKit.metadata "out/Release/net8.0/lib/ja/lib.resources.dll" in r
        Assert.That(resources (), Is.EqualTo [ "lib.Strings.ja.resources" ])
        // a translation added to the folder: the fileset is a dependency of the rule
        Directory.CreateDirectory "translations/ja/Forms" |> ignore
        File.WriteAllText ("translations/ja/Forms/Main.resx", RecordKit.resx [ "Title", "Shu" ])
        build "build-set-added"
        Assert.That(resources (), Is.EqualTo [ "lib.Forms.Main.ja.resources"; "lib.Strings.ja.resources" ])
        // an empty folder and no culture in the lock: nothing to build
        Directory.Delete ("translations/ja", true)
        Directory.CreateDirectory "translations/ja" |> ignore
        let e = Assert.Throws<XakeException>(fun () -> build "build-set-empty")
        Assert.That(e.Data0, Does.Contain "records none for 'ja' (it records no culture resources) and the script names no file")

    [<Test>]
    member x.``the script's resources join a culture the lock records; a name in both fails``() =
        fixture "10.0"
        File.WriteAllText ("lib/Strings.ja.resx", RecordKit.resx [ "Hello", "Konnichiwa" ])
        File.WriteAllText ("lib/Logo.ja.png", "logo\n")
        File.WriteAllText ("lib/lib.csproj", csproj signed "<EmbeddedResource Include=\"Logo.ja.png\" />")
        File.Delete "translations/ja/Strings.resx"
        File.WriteAllText ("translations/ja/Extra.resx", RecordKit.resx [ "More", "Motto" ])
        RecordKit.import x.TestOptions "import-merge" RecordKit.recordDefault [ "lib/lib.csproj" ] |> ignore
        let ja =
            (Lock.read (Roots.builtin (Directory.GetCurrentDirectory ())) (RecordKit.lockOf "lib" "Release")).Entries.Head.Recorded.Value.Satellites.Value.Cultures
            |> List.find (fst >> (=) "ja") |> snd
        Assert.That(ja |> List.map (fun r -> r.Name) |> List.sort, Is.EqualTo [ "lib.Logo.png"; "lib.Strings.ja.resources" ])
        x.Build "build-merge" [ "net8.0" ] None translations
        let _, _, resources = RecordKit.metadata "out/Release/net8.0/lib/ja/lib.resources.dll"
        Assert.That(resources, Is.EqualTo [ "lib.Extra.ja.resources"; "lib.Logo.png"; "lib.Strings.ja.resources" ])
        // the same resource from the script: a manifest name twice, found for a resx and for a
        // culture's non-resx file, named as msbuild names it (`Logo.ja.png` -> `lib.Logo.png`)
        File.WriteAllText ("translations/ja/Strings.ja.resx", RecordKit.resx [ "Hello", "Konnichiwa" ])
        File.WriteAllText ("translations/ja/Logo.ja.png", "logo\n")
        let e = Assert.Throws<XakeException>(fun () -> x.Build "build-twice" [ "net8.0" ] None translations)
        Assert.That(e.Data0, Does.Contain "would embed")
        Assert.That(e.Data0, Does.Contain "lib.Logo.png")
        Assert.That(e.Data0, Does.Contain "lib.Strings.ja.resources")
        Assert.That(e.Data0, Does.Contain " twice")
        // a file of another culture
        File.Delete "translations/ja/Strings.ja.resx"
        File.Delete "translations/ja/Logo.ja.png"
        File.WriteAllText ("translations/ja/Other.zh-CN.resx", RecordKit.resx [ "Hello", "Nihao" ])
        let e = Assert.Throws<XakeException>(fun () -> x.Build "build-other-culture" [ "net8.0" ] None translations)
        Assert.That(e.Data0, Does.Contain "is a resource of the culture 'zh-CN', not of the satellite's 'ja'")

    [<Test>]
    member x.``a resource without its neutral one warns, or fails; an attribute given replaces the read one``() =
        fixture "10.0"
        File.WriteAllText ("translations/ja/Missing.resx", RecordKit.resx [ "Gone", "Nai" ])
        RecordKit.import x.TestOptions "import-neutral" RecordKit.recordDefault [ "lib/lib.csproj" ] |> ignore
        x.Build "build-neutral-warn" [ "net8.0" ] None translations
        Assert.That(File.ReadAllText "build-neutral-warn.log", Does.Contain "lib.Missing.ja.resources has no neutral resource of that name in 'lib.dll'")
        let _, _, resources = RecordKit.metadata "out/Release/net8.0/lib/ja/lib.resources.dll"
        Assert.That(resources, Is.EqualTo [ "lib.Missing.ja.resources"; "lib.Strings.ja.resources" ])
        File.Delete "out/Release/net8.0/lib/ja/lib.resources.dll"
        let e =
            Assert.Throws<XakeException>(fun () ->
                x.Build "build-neutral-fail" [ "net8.0" ] None (fun c -> { translations c with NeutralCheck = NeutralCheck.Fail }))
        Assert.That(e.Data0, Does.Contain "lib.Missing.ja.resources has no neutral resource of that name in 'lib.dll'")
        // an attribute given: replaces the one read from the assembly, or adds to them
        File.Delete "translations/ja/Missing.resx"
        let given c = { translations c with Attributes = [ "AssemblyFileVersion", "9.8.7.6"; "AssemblyTrademark", "TM" ] }
        x.Build "build-attributes" [ "net8.0" ] None given
        let main = Satellite.readTemplate "out/Release/net8.0/lib/lib.dll"
        let sat = Satellite.readTemplate "out/Release/net8.0/lib/ja/lib.resources.dll"
        let attribute (t: Satellite.Template) name = t.Attributes |> List.tryFind (fst >> (=) ("System.Reflection." + name)) |> Option.map snd
        Assert.That(attribute main "AssemblyFileVersionAttribute", Is.EqualTo (Some "1.2.3.0"))
        Assert.That(attribute sat "AssemblyFileVersionAttribute", Is.EqualTo (Some "9.8.7.6"))
        Assert.That(attribute sat "AssemblyTrademarkAttribute", Is.EqualTo (Some "TM"))
        Assert.That(attribute sat "AssemblyCompanyAttribute", Is.EqualTo (Some "Co"))
        // a pseudo-attribute: the assembly's culture
        Assert.That((Reflection.AssemblyName.GetAssemblyName (Path.GetFullPath "out/Release/net8.0/lib/ja/lib.resources.dll")).CultureName, Is.EqualTo "ja")
        Assert.That(sat.Version, Is.EqualTo main.Version)

    [<Test>]
    member x.``the key must give the assembly's token: an unsigned assembly and another key fail``() =
        fixture "10.0"
        // the same library unsigned, and signed with another key, built by `dotnet build`
        for dir, signing in [ "plain", ""; "other", signed ] do
            Directory.CreateDirectory (dir + "/lib") |> ignore
            File.WriteAllText (dir + "/lib/lib.csproj", csproj signing "")
            File.WriteAllText (dir + "/lib/C.cs", "namespace Lib { public class C { } }\n")
            File.WriteAllText (dir + "/lib/Strings.resx", RecordKit.resx [ "Hello", "Hello" ])
        writeKey "other/key.snk"
        RecordKit.runDotnet "plain/lib" [ "build"; "-c"; "Release"; "-f"; "net8.0"; "-nologo"; "-v:q" ]
        RecordKit.runDotnet "other/lib" [ "build"; "-c"; "Release"; "-f"; "net8.0"; "-nologo"; "-v:q" ]
        RecordKit.import x.TestOptions "import-key" RecordKit.recordDefault [ "lib/lib.csproj" ] |> ignore
        // the lock's key switch, an unsigned assembly placed: fails before the compile
        let e = Assert.Throws<XakeException>(fun () -> x.Build "build-key-plain" [ "net8.0" ] (Some "plain/lib/bin/Release/net8.0/lib.dll") translations)
        Assert.That(e.Data0, Does.Contain "'lib.dll' is not signed, so its satellite must not be")
        Assert.That(File.Exists "out/Release/net8.0/lib/ja/lib.resources.dll", Is.False)
        // an assembly signed with another key placed: the satellite's token is compared after the compile
        let e = Assert.Throws<XakeException>(fun () -> x.Build "build-key-other" [ "net8.0" ] (Some "other/lib/bin/Release/net8.0/lib.dll") translations)
        Assert.That(e.Data0, Does.Contain "the satellite's public key token is")
        Assert.That(e.Data0, Does.Contain "it would never be loaded")
