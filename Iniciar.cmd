@echo off
cd /d "%~dp0"
set DOTNET_ENVIRONMENT=Development
set ASPNETCORE_ENVIRONMENT=Development
echo Abre http://127.0.0.1:5211 cuando el servidor este listo.
dotnet run --no-launch-profile --urls http://127.0.0.1:5211
pause
