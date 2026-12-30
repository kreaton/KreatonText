@echo off
setlocal enabledelayedexpansion
REM Deletes build output older than 7 days
set "ROOT=%~dp0build"
if not exist "%ROOT%" goto :missing

:loop
for /f "delims=" %%F in ('dir /b /s "%ROOT%\*.tmp"') do (
    echo Deleting %%F
    del /q "%%F"
)
goto :eof

:missing
echo Folder %ROOT% was not found.
exit /b 1
