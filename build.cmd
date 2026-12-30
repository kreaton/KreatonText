@echo off
rem Builds dist\KreatonText.exe. Needs the .NET 10 SDK: https://dotnet.microsoft.com/download
dotnet publish "%~dp0src\KreatonText" -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:PublishReadyToRun=true -p:DebugType=none -o "%~dp0dist"
if errorlevel 1 exit /b 1
echo.
echo Done: %~dp0dist\KreatonText.exe
