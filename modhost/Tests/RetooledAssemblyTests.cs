// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2332 slice J: the burst mod writes a rewritten copy of a DLL beside it (<c>X.zRetooled.dll</c>, the same assembly name) that declares
/// <c>KSPAssemblyDependency("KSP", 1, 13, 0)</c>. The original's loader reports that dependency as not met and does not start the copy; the host leaves it
/// out too, so one assembly of the name loads and no <c>FileLoadException</c> is reported. Fixtures: two tiny DLLs written with the metadata writer.
/// </summary>
[Collection("NativeWorld")]
public sealed class RetooledAssemblyTests : IDisposable
{
    private const string AssemblyName = "RetooledFixture2332";

    private readonly string _root = Path.Combine(
        OperatingSystem.IsWindows() ? @"C:\tmp\periapsis-tests" : Path.Combine(Path.GetTempPath(), "periapsis-tests"),
        "retooled-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // a loaded DLL may still be open; the test temp base is swept later
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [Fact]
    public void The_copy_that_needs_a_newer_game_is_held_and_the_plain_copy_is_not()
    {
        var (plain, retooled) = WriteFixture();

        var held = Assert.Single(NativeModLoader.NeedsNewerGame(new[] { plain, retooled }));

        Assert.Equal(retooled, held.Path);
        Assert.Equal(new Version(1, 13, 0), held.Needs);
        Assert.Null(NativeModLoader.GameVersionNeeded(plain));
    }

    [Fact]
    public void A_dependency_on_the_game_version_the_host_presents_is_met()
    {
        var dir = Path.Combine(_root, "Met");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "Met.dll");
        WriteDll(path, NativeModLoader.HostGameVersion);

        Assert.Empty(NativeModLoader.NeedsNewerGame(new[] { path }));
    }

    [Fact]
    public void Loading_the_folder_loads_one_assembly_of_the_name_and_reports_no_load_error()
    {
        WriteFixture();

        var loader = NativeModLoader.Load(Path.Combine(_root, "GameData"), "Burst");

        Assert.Single(loader.Assemblies, a => a.GetName().Name == AssemblyName);
        Assert.DoesNotContain(loader.Failures, f => f.Reason.Contains("FileLoadException", StringComparison.Ordinal));
        var notStarted = Assert.Single(loader.Failures, f => f.Assembly == AssemblyName + ".zRetooled.dll");
        Assert.Contains("1.13.0", notStarted.Reason, StringComparison.Ordinal);
    }

    private (string Plain, string Retooled) WriteFixture()
    {
        var dir = Path.Combine(_root, "GameData", "Burst", "Plugins");
        Directory.CreateDirectory(dir);
        var plain = Path.Combine(dir, AssemblyName + ".dll");
        var retooled = Path.Combine(dir, AssemblyName + ".zRetooled.dll");
        WriteDll(plain, null);
        WriteDll(retooled, new Version(1, 13, 0));
        return (plain, retooled);
    }

    /// <summary>A DLL of assembly <see cref="AssemblyName"/> with no types; with <paramref name="needsGame"/>, a <c>KSPAssemblyDependency("KSP", ...)</c>.</summary>
    private static void WriteDll(string path, Version? needsGame)
    {
        var md = new MetadataBuilder();
        var assembly = md.AddAssembly(md.GetOrAddString(AssemblyName), new Version(1, 0, 0, 0), default, default, 0, AssemblyHashAlgorithm.Sha1);
        md.AddModule(0, md.GetOrAddString(AssemblyName + ".dll"), md.GetOrAddGuid(Guid.NewGuid()), default, default);
        md.AddTypeDefinition(default, default, md.GetOrAddString("<Module>"), default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
        if (needsGame is not null)
        {
            var game = md.AddAssemblyReference(md.GetOrAddString("Assembly-CSharp"), new Version(0, 0, 0, 0), default, default, 0, default);
            var attributeType = md.AddTypeReference(game, default, md.GetOrAddString("KSPAssemblyDependency"));
            var signature = new BlobBuilder();
            new BlobEncoder(signature).MethodSignature(isInstanceMethod: true).Parameters(4, r => r.Void(), p =>
            {
                p.AddParameter().Type().String();
                p.AddParameter().Type().Int32();
                p.AddParameter().Type().Int32();
                p.AddParameter().Type().Int32();
            });
            var ctor = md.AddMemberReference(attributeType, md.GetOrAddString(".ctor"), md.GetOrAddBlob(signature));
            var value = new BlobBuilder();
            value.WriteUInt16(1); // prolog
            value.WriteSerializedString("KSP");
            value.WriteInt32(needsGame.Major);
            value.WriteInt32(needsGame.Minor);
            value.WriteInt32(Math.Max(needsGame.Build, 0));
            value.WriteUInt16(0); // no named arguments
            md.AddCustomAttribute(assembly, ctor, md.GetOrAddBlob(value));
        }
        var pe = new ManagedPEBuilder(new PEHeaderBuilder(imageCharacteristics: Characteristics.Dll | Characteristics.ExecutableImage),
            new MetadataRootBuilder(md), new BlobBuilder(), flags: CorFlags.ILOnly);
        var image = new BlobBuilder();
        pe.Serialize(image);
        using var file = File.Create(path);
        image.WriteContentTo(file);
    }
}
