# SPDX-License-Identifier: Apache-2.0
# Copyright 2026 Onack and the Periapsis contributors
<#
.SYNOPSIS
    Times the first read of never-read files (plan 2174): serial against N threads, for the DLLs and the .cfg files of a GameData folder.

.DESCRIPTION
    A start-up that touches thousands of files for the first time (an unzipped build, a mod set after the anti-virus cleared its scan cache) pays a latency per file (about
    4 ms for a small file, 50 ms for a DLL with Windows Defender), and that latency overlaps across threads. This script copies the *.dll and *.cfg files of -GameData to a
    fresh folder under -WorkDir (a copy has never been read, so its first read is the "cold" read), prints the first-read time one thread and -Threads threads (a second fresh
    copy for the parallel read), the warm re-read, and deletes its copies. The GameData folder is only read.

.PARAMETER GameData
    The GameData folder to measure (a runtime argument; no default).
.PARAMETER WorkDir
    Where the fresh copies go (default: the system temp folder). Each run makes and removes its own uniquely named subfolder.
.PARAMETER Threads
    The parallel read's thread count (default 16).
#>
param(
    [Parameter(Mandatory = $true)][string]$GameData,
    [string]$WorkDir = [IO.Path]::GetTempPath(),
    [int]$Threads = 16
)

$ErrorActionPreference = "Stop"
if (-not (Test-Path $GameData)) { throw "no GameData folder at $GameData" }

Add-Type -TypeDefinition 'using System;using System.IO;using System.Threading.Tasks;using System.Diagnostics;public static class ColdRead{public static long Run(string[] f,int dop){var sw=Stopwatch.StartNew();Parallel.ForEach(f,new ParallelOptions{MaxDegreeOfParallelism=dop},p=>{File.ReadAllBytes(p);});return sw.ElapsedMilliseconds;}}'

$work = Join-Path $WorkDir ("cold-read-" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    foreach ($kind in @("dll", "cfg")) {
        $files = @(Get-ChildItem $GameData -Recurse -Filter "*.$kind" -File)
        $mb = [math]::Round((($files | Measure-Object Length -Sum).Sum) / 1MB, 1)
        $make = {
            param($tag)
            $dir = Join-Path $work "$kind-$tag"
            New-Item -ItemType Directory -Path $dir | Out-Null
            $i = 0
            $list = New-Object System.Collections.Generic.List[string]
            foreach ($f in $files) { $p = Join-Path $dir ("{0}_{1}" -f $i++, $f.Name); Copy-Item $f.FullName $p; $list.Add($p) }
            $list.ToArray()
        }
        $serialCopy = & $make "serial"
        $parallelCopy = & $make "parallel"
        $serial = [ColdRead]::Run($serialCopy, 1)
        $warm = [ColdRead]::Run($serialCopy, 1)
        $parallel = [ColdRead]::Run($parallelCopy, $Threads)
        "{0}: {1} files, {2} MB: first read 1 thread {3} ms, {4} threads {5} ms; re-read 1 thread {6} ms" -f $kind, $files.Count, $mb, $serial, $Threads, $parallel, $warm
    }
}
finally {
    Remove-Item $work -Recurse -Force
}
