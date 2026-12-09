@echo off
cd /d "%~dp0"
set DOTNET_ROLL_FORWARD=Major
echo Starting OmniBonk LAN/Matchmaking Server (HTTP/WS :5000, UDP :5678)...
dotnet exec --roll-forward Major "%~dp0OmniBonk.Server.dll" --urls "http://0.0.0.0:5000"
pause
