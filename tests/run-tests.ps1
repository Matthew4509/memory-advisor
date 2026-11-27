# Builds and runs the logic tests and the admin-helper tests.
# The helper tests redirect HKLM to a throwaway HKCU key for their own process and stop if the redirect isn't live.
# Nothing here touches the real page file setting.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$csc = Get-ChildItem "$env:ProgramFiles\dotnet\sdk\*\Roslyn\bincore\csc.dll" | Sort-Object FullName -Descending | Select-Object -First 1
$out = Join-Path $env:TEMP 'MemoryAdvisorTests'
New-Item -ItemType Directory -Force $out | Out-Null
$refs = 'mscorlib','System','System.Core','System.Drawing','System.Windows.Forms','System.Management' | ForEach-Object { "/r:$fw\$_.dll" }
$src = Get-ChildItem "$root\src\*.cs" | Where-Object Name -ne 'Program.cs' | ForEach-Object { $_.FullName }
$fail = 0
foreach ($t in 'Harness','HelperTest') {
    & dotnet $csc.FullName /nologo /noconfig /nostdlib+ /target:exe /langversion:latest /nowarn:0162 "/out:$out\$t.exe" @refs @src "$root\tests\$t.cs"
    if ($LASTEXITCODE -ne 0) { throw "Build of $t failed." }
    Write-Host "`n===== $t ====="
    & "$out\$t.exe"
    if ($LASTEXITCODE -ne 0) { $fail++ }
}
if ($fail) { Write-Host "`n$fail test set(s) had failures."; exit 1 } else { Write-Host "`nAll test sets passed." }
