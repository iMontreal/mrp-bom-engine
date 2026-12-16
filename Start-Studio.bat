@echo off
setlocal
dotnet run --project "%~dp0src\MrpBom.Studio\MrpBom.Studio.csproj" -c Release
endlocal
