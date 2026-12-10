"""Run the PS5.1 trace controller solely against a fake WPR boundary."""
from pathlib import Path
import subprocess

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'jobs/test_workspace/surface-trace-capture'
OUT.mkdir(parents=True, exist_ok=True)
test = OUT / 'trace-contract.ps1'
test.write_text(r'''
$ErrorActionPreference='Stop'
Set-StrictMode -Version 2
. $args[0]
$script:checks=0
function Check($name,$ok){$script:checks++;if(-not $ok){throw "ASSERT: $name"}}
$script:fake=@{}
function Reset-Fake {
 $script:fake=@{Calls=(New-Object Collections.ArrayList);Active=$false;StartFail=$false;ExportFail=$false;CancelFailures=0;StopFailures=0;Size=16;Thermal=$true}
}
$runner={param([string[]]$Arguments)
 [void]$script:fake.Calls.Add(@($Arguments))
 $op=$Arguments[0]
 if($op -in @('-start','-stop','-cancel')){
  if($Arguments[-2] -ne '-instancename' -or $Arguments[-1] -notmatch '^CIM2Diag-[0-9a-f]{32}$'){throw 'unsafe instance command'}
 }
 if($op -eq '-profiles'){return @{ExitCode=0;Output=" GeneralProfile  Triage`n CPU  CPU`n GPU  GPU`n Power  Power`n Thermal  Thermal`n VirtualAllocation  Alloc"}}
 if($op -eq '-profiledetails'){
  if(-not $script:fake.Thermal -and $Arguments[1] -eq 'Thermal.Light'){return @{ExitCode=1;Output='unsupported'}}
  return @{ExitCode=0;Output='supported'}
 }
 if($op -eq '-exportprofile'){
  if($script:fake.ExportFail){throw 'export failed before start'}
  [IO.File]::WriteAllText($Arguments[2],'<WindowsPerformanceRecorder Version="1.0"><Profiles><SystemCollector Id="S" Name="S"><BufferSize Value="1024"/><Buffers Value="9999"/></SystemCollector><EventCollector Id="E" Name="E"><BufferSize Value="1024"/><Buffers Value="9999" PercentageOfTotalMemory="true" MaximumBufferSpace="9999"/></EventCollector><Profile Id="P.Light.Memory" Name="P" DetailLevel="Light" LoggingMode="Memory"><Collectors><SystemCollectorId Value="S"/><EventCollectorId Value="E"/></Collectors></Profile></Profiles></WindowsPerformanceRecorder>')
  return @{ExitCode=0;Output='exported'}
 }
 if($op -eq '-start'){$script:fake.Active=$true;if($script:fake.StartFail){throw 'partial start'};return @{ExitCode=0;Output='started'}}
 if($op -eq '-cancel'){
  if($script:fake.CancelFailures -gt 0){$script:fake.CancelFailures--;return @{ExitCode=1;Output='cancel failed'}}
  $script:fake.Active=$false;return @{ExitCode=0;Output='canceled'}
 }
 if($op -eq '-stop'){
  if($script:fake.StopFailures -gt 0){$script:fake.StopFailures--;return @{ExitCode=1;Output='stop failed'}}
  $script:fake.Active=$false;$stream=[IO.File]::Create($Arguments[1]);$stream.SetLength($script:fake.Size);$stream.Dispose()
  return @{ExitCode=0;Output='saved'}
 }
 throw "Unexpected fake operation $op"
}
$space={param($Path) return 8GB}
# A script-scoped root avoids relying on caller scopes inside scriptblocks.
$script:testRoot=$args[1]
function New-TestTrace([bool]$arm=$true,$log=$null){New-Cim2TraceCapture -OutputDirectory (Join-Path $script:testRoot ([guid]::NewGuid().ToString('N'))) -ArmTrace:$arm -Runner $runner -SpaceProbe $space -LogSink $log}
Reset-Fake;$h=New-TestTrace $false;Start-Cim2TraceCapture $h;Stop-Cim2TraceCapture $h
Check 'unarmed controller never invokes WPR' ($script:fake.Calls.Count -eq 0)
Reset-Fake;$h=New-TestTrace;Start-Cim2TraceCapture $h
Check 'start owns independent ring' ($h.Owned -and $script:fake.Active)
$start=@($script:fake.Calls | Where-Object {$_[0] -eq '-start'})[0]
Check 'memory mode omits filemode' (-not ($start -contains '-filemode'))
[xml]$xml=[IO.File]::ReadAllText($h.ProfilePath);$bytes=0L
foreach($c in $xml.SelectNodes('//SystemCollector|//EventCollector')){$bytes += [long]$c.BufferSize.Value * [long]$c.Buffers.Value * 1024;Check 'percentage allocation removed' (-not $c.Buffers.HasAttribute('PercentageOfTotalMemory'))}
Check 'requested buffers stay inside 128 MiB' ($bytes -le 128MB)
Update-Cim2TraceCapture $h -ElapsedSeconds 10;Request-Cim2TraceIncident $h -Kind 'F8'
Request-Cim2TraceIncident $h -Kind 'automatic' -ElapsedSeconds 20
Update-Cim2TraceCapture $h -ElapsedSeconds 39
Check 'incident waits thirty seconds' ($h.SavedCount -eq 0)
Update-Cim2TraceCapture $h -ElapsedSeconds 40
Check 'incident saves and rearms once' ($h.SavedCount -eq 1 -and $h.Owned)
Request-Cim2TraceIncident $h -Kind 'second';Update-Cim2TraceCapture $h -ElapsedSeconds 70
Check 'second save stops rearming' ($h.SavedCount -eq 2 -and -not $h.Owned)
Request-Cim2TraceIncident $h -Kind 'third';Stop-Cim2TraceCapture $h
Check 'all traces capped at two including finish' (@($script:fake.Calls | Where-Object {$_[0] -eq '-stop'}).Count -eq 2)
Reset-Fake;$h=New-TestTrace;Start-Cim2TraceCapture $h;Stop-Cim2TraceCapture $h
Check 'ordinary finish saves recent ring' ($h.SavedCount -eq 1 -and -not $h.Owned)
Reset-Fake;$script:fake.StartFail=$true;$h=New-TestTrace $true {throw 'logging broken'};Start-Cim2TraceCapture $h
Check 'partial start and failed logging still clean own ring' (-not $h.Owned -and -not $script:fake.Active -and $h.LogFailures -gt 0)
Reset-Fake;$script:fake.StopFailures=1;$h=New-TestTrace;Start-Cim2TraceCapture $h;Stop-Cim2TraceCapture $h
Check 'failed save falls back to scoped cancel' (-not $h.Owned -and -not $script:fake.Active)
Reset-Fake;$script:fake.StartFail=$true;$script:fake.CancelFailures=2;$h=New-TestTrace;Start-Cim2TraceCapture $h;Stop-Cim2TraceCapture $h
Check 'two failed cleanup attempts retain ownership and recovery command' ($h.Owned -and $h.CleanupAttempts -eq 2 -and $h.RecoveryCommand.Contains($h.InstanceName))
Check 'cleanup retry count is bounded across repeated finish' (@($script:fake.Calls | Where-Object {$_[0] -eq '-cancel'}).Count -eq 2)
Reset-Fake;$script:fake.ExportFail=$true;$h=New-TestTrace $true {throw 'logging broken'};Start-Cim2TraceCapture $h;Stop-Cim2TraceCapture $h
Check 'pre-start failure never cancels an unowned session' (-not $h.Owned -and @($script:fake.Calls | Where-Object {$_[0] -eq '-cancel'}).Count -eq 0)
Reset-Fake;$a=New-TestTrace;$b=New-TestTrace;Start-Cim2TraceCapture $a;Start-Cim2TraceCapture $b;Stop-Cim2TraceCapture $a
$stops=@($script:fake.Calls | Where-Object {$_[0] -eq '-stop' -or $_[0] -eq '-cancel'})
Check 'finishing one handle never targets another instance' ($stops.Count -eq 1 -and $stops[0][-1] -eq $a.InstanceName -and $b.Owned)
Stop-Cim2TraceCapture $b
Reset-Fake;$script:fake.Size=33MB;$h=New-Cim2TraceCapture -OutputDirectory (Join-Path $script:testRoot 'oversized') -ArmTrace -Runner $runner -SpaceProbe $space -MaxTraceBytes 32MB
Start-Cim2TraceCapture $h;Request-Cim2TraceIncident $h -Kind 'oversized';Update-Cim2TraceCapture $h -ElapsedSeconds 30
Check 'oversized evidence retained and future capture disabled' ($h.SavedCount -eq 1 -and $h.Saved[0].Oversized -and [IO.File]::Exists($h.Saved[0].Path) -and -not $h.Owned -and -not $h.Enabled)
Reset-Fake;$h=New-Cim2TraceCapture -OutputDirectory (Join-Path $script:testRoot 'lowspace') -ArmTrace -Runner $runner -SpaceProbe {param($Path) 1MB}
Start-Cim2TraceCapture $h;Stop-Cim2TraceCapture $h
Check 'low free space cancels own ring without save' (-not $h.Owned -and @($script:fake.Calls | Where-Object {$_[0] -eq '-stop'}).Count -eq 0)
Reset-Fake;$script:fake.Thermal=$false;$h=New-TestTrace;Start-Cim2TraceCapture $h -ProfileMode virtualallocation;Stop-Cim2TraceCapture $h
$export=@($script:fake.Calls | Where-Object {$_[0] -eq '-exportprofile'})[0]
Check 'deep mode explicitly selects allocation and skips unsupported thermal' ($export[1].Contains('VirtualAllocation.Verbose') -and -not $export[1].Contains('Thermal'))
Check 'GUID handles are distinct' ($h.InstanceName -ne (New-TestTrace).InstanceName)
Write-Output ('PASS fake WPR trace controller checks='+$script:checks)
''', encoding='utf-8-sig')
subprocess.run(['powershell.exe', '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', str(test),
                str(ROOT / 'tools/diagnostics/TraceCapture.ps1'), str(OUT)], check=True, timeout=90)
