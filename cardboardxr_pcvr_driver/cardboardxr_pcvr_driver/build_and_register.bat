@echo off
setlocal
cmake -G "Visual Studio 17 2022" -A x64 -B build_out
if errorlevel 1 exit /b 1
cmake --build build_out --config Release
if errorlevel 1 exit /b 1
ctest --test-dir build_out -C Release --output-on-failure
if errorlevel 1 exit /b 1

set "VRPATHREG=C:\Program Files (x86)\Steam\steamapps\common\SteamVR\bin\win64\vrpathreg.exe"
if not exist "%VRPATHREG%" (
    for /f "tokens=2,*" %%A in ('reg query "HKCU\Software\Valve\Steam" /v SteamPath 2^>nul') do (
        set "VRPATHREG=%%B\steamapps\common\SteamVR\bin\win64\vrpathreg.exe"
    )
)
if exist "%VRPATHREG%" (
    "%VRPATHREG%" adddriver "%~dp0cardboardxr_hmd"
    echo Registered %~dp0cardboardxr_hmd with SteamVR.
) else (
    echo Built successfully! Register manually with vrpathreg.exe adddriver "%~dp0cardboardxr_hmd"
)
endlocal
