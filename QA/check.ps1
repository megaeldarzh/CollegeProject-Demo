$ErrorActionPreference = 'Stop'
$env:QA = Join-Path $env:TEMP ("KveCheck-" + [guid]::NewGuid().ToString('N'))
$env:KVE_TEST_COPY = '1'
if ([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners().Port -contains 5197) { throw 'Port 5197 in use' }
Expand-Archive -LiteralPath "$PSScriptRoot\..\CollegeDemo.zip" -DestinationPath $env:QA
$server = Start-Process "$env:QA\WebApp.exe" -WorkingDirectory $env:QA -ArgumentList '--urls http://127.0.0.1:5197 --Logging:EventLog:LogLevel:Default None' -WindowStyle Hidden -PassThru
try {
    Start-Sleep -Seconds 4
    if ($server.HasExited) { throw 'Server unavailable' }
    node "$PSScriptRoot\check.cjs"
    if ($LASTEXITCODE) { throw 'Check failed' }
} finally {
    if (!$server.HasExited) { Stop-Process -Id $server.Id }
}
