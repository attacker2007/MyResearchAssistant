@echo off
title My Research Assistant
if exist "%~dp0MyResearchAssistant\bin\Debug\net8.0-windows10.0.26100.0\win-x64\MyResearchAssistant.exe" (
    cd /d "%~dp0MyResearchAssistant\bin\Debug\net8.0-windows10.0.26100.0\win-x64"
) else if exist "%~dp0MyResearchAssistant\bin\x64\Debug\net8.0-windows10.0.26100.0\win-x64\MyResearchAssistant.exe" (
    cd /d "%~dp0MyResearchAssistant\bin\x64\Debug\net8.0-windows10.0.26100.0\win-x64"
)
start "" "MyResearchAssistant.exe"
