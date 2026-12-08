@echo off
setlocal
cd /d "%~dp0"

where dotnet >nul 2>&1
if errorlevel 1 (
    echo ERROR: .NET SDK 10 is required.
    exit /b 1
)

dotnet --list-sdks | findstr /R "^10\." >nul
if errorlevel 1 (
    echo ERROR: .NET SDK 10 was not found.
    exit /b 1
)

set "GAME_ROOT=..\.."
set "HARMONY_PATH=%GAME_ROOT%\..\..\workshop\content\294100\2009463077\1.7\Assemblies\0Harmony.dll"

if not exist "%GAME_ROOT%\Assembly-CSharp.dll" (
    echo ERROR: Missing "%GAME_ROOT%\Assembly-CSharp.dll".
    exit /b 1
)
if not exist "%GAME_ROOT%\UnityStubs.dll" (
    echo ERROR: Missing "%GAME_ROOT%\UnityStubs.dll".
    exit /b 1
)
if not exist "%HARMONY_PATH%" (
    echo ERROR: Missing "%HARMONY_PATH%".
    exit /b 1
)

dotnet build "Source\SaveMapImport.csproj" --configuration Release --nologo
exit /b %ERRORLEVEL%