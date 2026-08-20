@echo off
title My Research Assistant Direct Launcher
echo Terminating any existing background instances...
taskkill /F /IM MyResearchAssistant.exe 2>nul
echo Launching MyResearchAssistant...
start "" "%~dp0MyResearchAssistant\bin\Debug\net8.0-windows10.0.26100.0\win-x64\MyResearchAssistant.exe"
exit
