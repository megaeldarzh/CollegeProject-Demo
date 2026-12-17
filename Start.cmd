@echo off
setlocal
cd /d "%~dp0"
if not exist WebApp.exe (
  echo Extract CollegeDemo.zip into a writable folder and run Start.cmd there.
  pause
  exit /b 1
)
set "KVE_PORT="
for /f %%P in ('powershell.exe -NoProfile -Command "$busy=[Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners().Port; foreach($p in 5165..5175){if($busy -notcontains $p){$p;break}}"') do set "KVE_PORT=%%P"
if not defined KVE_PORT (
  echo No available local port in 5165-5175. Close the previous server and try again.
  pause
  exit /b 1
)
if not "%KVE_PORT%"=="5165" echo Port 5165 is busy. Using %KVE_PORT%.
echo Open http://127.0.0.1:%KVE_PORT% in your browser. Press Ctrl+C to stop.
WebApp.exe --urls http://127.0.0.1:%KVE_PORT% --Logging:EventLog:LogLevel:Default None
if errorlevel 1 pause
