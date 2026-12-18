@echo off
title GitHub Project Sync Monitor
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0check-repos.ps1" %*
