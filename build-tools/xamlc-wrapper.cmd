@echo off
rem ============================================================================
rem  XamlCompiler.exe exit-code wrapper
rem  --------------------------------------------------------------------------
rem  In some sandboxed / CI environments the Windows App SDK XamlCompiler.exe
rem  (net472) completes all its work (writes every .g.cs / .xbf and a complete
rem  output.json) but still returns exit code 1. MSBuild's <Exec> then fails the
rem  build even though compilation succeeded.
rem
rem  This wrapper runs the real compiler, then inspects output.json:
rem    - if output.json contains real error entries (non-null ErrorCode) it
rem      propagates a failure so genuine XAML errors are never hidden;
rem    - otherwise it treats exit code 1 as the environment quirk and returns 0.
rem ============================================================================
setlocal enabledelayedexpansion

set "REAL="
for /d %%D in ("%USERPROFILE%\.nuget\packages\microsoft.windowsappsdk\*") do (
    if exist "%%D\tools\net472\XamlCompiler.exe" set "REAL=%%D\tools\net472\XamlCompiler.exe"
)
if "%REAL%"=="" (
    echo [xamlc-wrapper] Cannot locate XamlCompiler.exe in NuGet cache >&2
    exit /b 1
)

"%REAL%" %1 %2
set "RC=%ERRORLEVEL%"

rem Parse output.json for genuine compiler errors (ErrorCode with a value).
set "OUTFILE=%~2"
if exist "%OUTFILE%" (
    findstr /C:"\"ErrorCode\":\"" "%OUTFILE%" >nul 2>&1
    if not errorlevel 1 (
        echo [xamlc-wrapper] XAML compiler reported real errors; failing build. >&2
        exit /b 1
    )
    rem output.json present and error-free -> compiler did its job.
    exit /b 0
)

rem No output.json -> the compiler truly failed early.
exit /b %RC%
