# Local NuGet feed (Godot double-precision build)

The `.nupkg` files in this folder are build outputs, not source. They are git-ignored and are
produced by the engine build script (see `godot/README.md`): Godot 4.7.2-stable built from source with
`precision=double` and the .NET module. They hold `Godot.NET.Sdk`, `GodotSharp`, `GodotSharpEditor` and
`Godot.SourceGenerators` at 4.7.2.

`nuget.config` maps `Godot.*` and `GodotSharp*` to this folder only. Do not copy single-precision
packages from nuget.org here.
