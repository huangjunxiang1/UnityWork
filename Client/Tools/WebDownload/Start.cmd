@echo off
node "%~dp0server.mjs" 8091
if errorlevel 1 pause
