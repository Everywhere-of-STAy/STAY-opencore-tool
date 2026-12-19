@echo off
chcp 65001 >nul
setlocal enabledelayedexpansion
title STAY-opencore tool - 一键编译打包

echo.
echo  ============================================================
echo   STAY-opencore tool  ^|  一键编译打包脚本
echo  ============================================================
echo.

rem ----------------------------------------------------------------
rem  1. 定位 MSBuild
rem     优先用 VS2022 的 MSBuild（.NET Framework 运行时，能正确生成
rem     xbf 二进制 XAML）；找不到则回退到 dotnet SDK 的 MSBuild。
rem ----------------------------------------------------------------
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
set "MSBUILD="

if exist "%VSWHERE%" (
    for /f "usebackq tokens=*" %%i in (`"%VSWHERE%" -latest -products * -requires Microsoft.Component.MSBuild -property installationPath`) do (
        set "VSINSTALL=%%i"
    )
)

if defined VSINSTALL (
    if exist "%VSINSTALL%\MSBuild\Current\Bin\amd64\MSBuild.exe" (
        set "MSBUILD=%VSINSTALL%\MSBuild\Current\Bin\amd64\MSBuild.exe"
    ) else if exist "%VSINSTALL%\MSBuild\Current\Bin\MSBuild.exe" (
        set "MSBUILD=%VSINSTALL%\MSBuild\Current\Bin\MSBuild.exe"
    )
)

rem 兼容只装了 BuildTools 的机器
if not defined MSBUILD (
    if exist "%ProgramFiles(x86)%\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\amd64\MSBuild.exe" (
        set "MSBUILD=%ProgramFiles(x86)%\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\amd64\MSBuild.exe"
    )
)

if not defined MSBUILD (
    echo  [!] 未找到 Visual Studio MSBuild，尝试用 dotnet SDK 的 msbuild...
    where dotnet >nul 2>&1
    if errorlevel 1 (
        echo  [X] 未找到 dotnet，请先安装 .NET 8 SDK 或 Visual Studio 2022。
        goto :fail
    )
    set "USE_DOTNET=1"
)

if defined MSBUILD (
    echo  [OK] 使用 VS MSBuild: !MSBUILD!
) else (
    echo  [OK] 使用 dotnet SDK msbuild
)

rem ----------------------------------------------------------------
rem  2. 还原 NuGet 包
rem ----------------------------------------------------------------
echo.
echo  [1/3] 还原 NuGet 依赖...
cd /d "%~dp0"
if defined USE_DOTNET (
    dotnet restore OCAT.WinUI.sln -p:Platform=x64
) else (
    "!MSBUILD!" OCAT.WinUI.sln /t:Restore /p:Platform=x64 /v:minimal /nologo
)
if errorlevel 1 (
    echo  [X] NuGet 还原失败，请检查网络或 NuGet 源配置。
    goto :fail
)

rem ----------------------------------------------------------------
rem  3. 编译（Release / x64）
rem ----------------------------------------------------------------
echo.
echo  [2/3] 编译 Release x64...
if defined USE_DOTNET (
    dotnet build OCAT.WinUI.sln -c Release -p:Platform=x64 --no-restore -v:minimal
) else (
    "!MSBUILD!" OCAT.WinUI.sln /t:Build /p:Configuration=Release /p:Platform=x64 /p:RestorePackages=false /v:minimal /nologo
)
if errorlevel 1 (
    echo  [X] 编译失败。请把上面的错误输出发给我。
    goto :fail
)

rem ----------------------------------------------------------------
rem  4. 打包文件夹版 zip
rem ----------------------------------------------------------------
echo.
echo  [3/4] 打包文件夹版...
set "OUTDIR=%~dp0src\OCAT.WinUI\bin\x64\Release\net8.0-windows10.0.19041.0"
set "PKGDIR=%~dp0release\STAY-opencore-tool"

if not exist "%OUTDIR%" (
    echo  [X] 找不到编译输出目录：%OUTDIR%
    goto :fail
)

if exist "%PKGDIR%" rd /s /q "%PKGDIR%"
mkdir "%PKGDIR%"

rem 复制运行所需文件（排除 pdb 调试符号，保留 exe/dll/json/plist/ico）
xcopy /E /Y /Q "%OUTDIR%\*" "%PKGDIR%\" >nul
if exist "%PKGDIR%\*.pdb" del /Q "%PKGDIR%\*.pdb"

rem 用 PowerShell 压缩为 zip（Windows 10+ 内置）
powershell -NoProfile -Command "Compress-Archive -Path '%PKGDIR%\*' -DestinationPath '%~dp0release\STAY-opencore-tool.zip' -Force"

rem ----------------------------------------------------------------
rem  5. 发布单文件版（内置 .NET + WinAppSDK，拷走即用）
rem ----------------------------------------------------------------
echo.
echo  [4/4] 发布单文件版（自包含，约 63 MB）...
set "SINGLEEXE=%~dp0release\single-file\STAY-opencore-tool.exe"
if exist "%SINGLEEXE%" del /Q "%SINGLEEXE%"

where dotnet >nul 2>&1
if errorlevel 1 (
    echo  [!] 未找到 dotnet，跳过单文件版（文件夹版已打包完成）。
    goto :done
)

rem 单文件瘦身配置已固化在 csproj，这里只需带 RID 发布
dotnet publish "%~dp0src\OCAT.WinUI\OCAT.WinUI.csproj" -c Release -r win-x64 -p:Platform=x64 -o "%~dp0release\single-file" -v:minimal
if errorlevel 1 (
    echo  [!] 单文件版发布失败，但文件夹版已打包完成。
    goto :done
)

if not exist "%SINGLEEXE%" (
    echo  [!] 单文件 exe 未生成，跳过。
    goto :done
)

rem 单文件 zip（用 Python zipfile，比 Compress-Archive 更稳）
where python >nul 2>&1
if errorlevel 1 (
    powershell -NoProfile -Command "Compress-Archive -Path '%SINGLEEXE%' -DestinationPath '%~dp0release\STAY-opencore-tool-singlefile.zip' -Force"
) else (
    python -c "import zipfile,os,sys;z=zipfile.ZipFile(sys.argv[2],'w',zipfile.ZIP_DEFLATED,compresslevel=6);z.write(sys.argv[1],os.path.basename(sys.argv[1]));z.close()" "%SINGLEEXE%" "%~dp0release\STAY-opencore-tool-singlefile.zip"
)

:done
echo.
echo  ============================================================
echo   编译打包完成！
echo  ------------------------------------------------------------
echo   文件夹版: %~dp0release\STAY-opencore-tool.zip  (11 MB, 启动快)
echo   程序目录: %PKGDIR%
if exist "%~dp0release\STAY-opencore-tool-singlefile.zip" (
echo   单文件版: %~dp0release\STAY-opencore-tool-singlefile.zip  (57 MB, 拷走即用)
echo   单文件exe: %SINGLEEXE%
)
echo  ============================================================
echo.
echo  说明：
echo   · 文件夹版：整包解压后双击 exe，首启约 0.15 秒
echo   · 单文件版：只需一个 exe，拷到任意 Win10 1809+ x64 机器双击即用；
echo              首次解包约 20~45 秒，之后约 0.6 秒
echo.
pause
exit /b 0

:fail
echo.
echo  编译未完成，请检查上面的错误信息。
echo.
pause
exit /b 1
