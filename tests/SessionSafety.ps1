# Windows PowerShell Core, after a Release build. No physical capture or real user data.
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$bin = Join-Path $repo 'src/Frame.App/bin/Release/net8.0-windows10.0.19041.0'
Add-Type -Path "$bin/Frame.Core.dll"
[void][Reflection.Assembly]::LoadFrom("$bin/FRAME.dll")
$root = Join-Path $repo ('work/session-safety-' + [guid]::NewGuid().ToString('N'))
$flags = [Reflection.BindingFlags]'NonPublic,Instance'
$type = [Frame.App.CaptureCoordinator]
function New-TestSession($engine, $name) {
    $path = Join-Path $root $name
    [void](New-Item -ItemType Directory -Path $path)
    $type.GetField('sessionRoot', $flags).SetValue($engine, $path)
    $marker = Join-Path $path 'marker.txt'
    Set-Content -LiteralPath $marker -Value 'synthetic'
    return $marker
}
function Assert-Marker($marker, $expected) {
    if ((Test-Path -LiteralPath $marker) -ne $expected) { throw "Unexpected recovery state for $marker" }
}
foreach ($case in 'fault','reset','retry','clean','preserve','discard','locked') {
    $engine = [Frame.App.CaptureCoordinator]::new($root)
    $marker = New-TestSession $engine $case
    if ($case -in 'fault','reset','retry') {
        $signal = [Frame.Core.FaultSignals]::new($true,$false,$false,$null,'low disk')
        [void]$type.GetMethod('Fail',$flags).Invoke($engine,@($signal)).GetAwaiter().GetResult()
        Assert-Marker $marker $true
        if ($case -ne 'fault') { $engine.ResetFault() }
        if ($case -eq 'retry') { $retry = New-TestSession $engine 'next-success' }
    }
    if ($case -eq 'preserve') { $type.GetMethod('PreserveRecovery',$flags).Invoke($engine,@()) }
    if ($case -in 'discard','locked') {
        $engine.FastFinish = $true
        $machine = $type.GetField('machine',$flags).GetValue($engine)
        $machine.Move('Starting')
        $machine.Move('Recording')
        $handle = if ($case -eq 'locked') { [IO.File]::OpenRead($marker) }
        $failed = $false
        try { [void]$type.GetMethod('DiscardAdvanced',$flags).Invoke($engine,@()).GetAwaiter().GetResult() }
        catch {
            if ($_.Exception.GetBaseException().Message -notmatch 'marker.txt|used by another process' -and $_.Exception.ToString() -notmatch 'Could not fully discard') { throw }
            $failed = $true
        }
        finally { if ($handle) { $handle.Dispose() } }
        if ($failed -ne ($case -eq 'locked')) { throw "Discard outcome incorrect for $case" }
    }
    [void]$engine.DisposeAsync().AsTask().GetAwaiter().GetResult()
    Assert-Marker $marker ($case -notin 'clean','discard')
    if ($case -eq 'retry') { Assert-Marker $retry $false }
    "PASS $case"
}
