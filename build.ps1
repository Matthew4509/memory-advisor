# Builds bin\MemoryAdvisor.exe (single file, .NET Framework 4.8, no install needed).
# Uses the C# compiler that ships with the .NET SDK against the Framework libraries already in Windows.
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$csc = Get-ChildItem "$env:ProgramFiles\dotnet\sdk\*\Roslyn\bincore\csc.dll" | Sort-Object FullName -Descending | Select-Object -First 1
if (-not $csc) { throw "No .NET SDK found. Install the .NET SDK, or build with Visual Studio." }
New-Item -ItemType Directory -Force "$here\bin" | Out-Null
$refs = 'mscorlib','System','System.Core','System.Drawing','System.Windows.Forms','System.Management' | ForEach-Object { "/r:$fw\$_.dll" }
$src = Get-ChildItem "$here\src\*.cs" | ForEach-Object { $_.FullName }
& dotnet $csc.FullName /nologo /noconfig /nostdlib+ /target:winexe /langversion:latest /optimize+ /platform:anycpu `
    "/win32manifest:$here\app.manifest" "/out:$here\bin\MemoryAdvisor.exe" @refs @src
if ($LASTEXITCODE -ne 0) { throw "Build failed." }
Get-Item "$here\bin\MemoryAdvisor.exe" | Select-Object Name, Length
