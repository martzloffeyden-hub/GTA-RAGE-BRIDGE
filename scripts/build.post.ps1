param([string]$Root, [string]$Out, [string]$GameDir)
$ErrorActionPreference = 'Stop'
# 1) PatchSig: RPH is C++/CLI and exposes NativeString.Value as "sbyte modopt(IsSignUnspecifiedByte)*", which C# cannot
#    declare. Mono.Cecil (third-party, NOT committed) adds the modifier to the compiled dll.
#    Get Mono.Cecil.dll (NuGet package "Mono.Cecil", net40 lib) and put it in tools\_deps\.
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$cecil = Join-Path $Root 'tools\_deps\Mono.Cecil.dll'
if (!(Test-Path $cecil)) { throw "tools\_deps\Mono.Cecil.dll missing: download the NuGet package Mono.Cecil (https://www.nuget.org/packages/Mono.Cecil) and copy lib\net40\Mono.Cecil.dll there" }
Copy-Item $cecil $Out -Force
$dll = Join-Path $Out 'RageBridge.dll'
& $csc /nologo /target:exe /warnaserror "/out:$Out\PatchSig.exe" "/r:$Out\Mono.Cecil.dll" (Join-Path $Root 'tools\PatchSig.cs') | Out-Null
if ($LASTEXITCODE) { throw 'PatchSig does not compile' }
& "$Out\PatchSig.exe" $dll
if ($LASTEXITCODE) { throw 'PatchSig failed' }
# 2) Unit tests of the pure logic (they load the patched dll).
Copy-Item (Join-Path $GameDir 'ScriptHookVDotNet3.dll') $Out -Force
$refs = @("/r:$Out\RageBridge.dll", "/r:$Out\ScriptHookVDotNet3.dll", '/r:System.Windows.Forms.dll', '/r:System.Core.dll', '/r:System.Xml.dll', '/r:System.Xml.Linq.dll', '/r:Microsoft.CSharp.dll')
& $csc /nologo /target:exe /warnaserror "/out:$Out\RulesTests.exe" @refs (Join-Path $Root 'tests\RulesTests.cs') | Out-Null
if ($LASTEXITCODE) { throw 'RulesTests does not compile' }
$env:GTAV_DIR = $GameDir # enables the optional checks on real LSPDFR data files
$res = & "$Out\RulesTests.exe" 2>&1
$code = $LASTEXITCODE
$res | Select-Object -Last 3
if ($code) { throw "RulesTests failed ($code)" }
'TESTS_PASSED RulesTests'
# 3) BindCheck (optional): loads the LSPDFR plugins installed in the game against RageBridge.dll and reports API gaps.
if (Test-Path (Join-Path $GameDir 'plugins\LSPDFR')) {
  & $csc /nologo /target:exe /warnaserror "/out:$Out\BindCheck.exe" @refs (Join-Path $Root 'tools\BindCheck.cs') | Out-Null
  if ($LASTEXITCODE) { throw 'BindCheck does not compile' }
  & "$Out\BindCheck.exe" $GameDir (Join-Path $Out 'bindcheck.txt') | Select-Object -Last 2
  "BINDCHECK_GAPS $LASTEXITCODE (informational)"
  $global:LASTEXITCODE = 0
} else { 'BINDCHECK skipped: no plugins\LSPDFR folder in -GameDir' }
