@echo off
setlocal
set "UNITY_RPC_PORT=8088"
title Unity RPC - Web
if exist "%~dp0bin\web\RpcWeb.dll" (
    dotnet "%~dp0bin\web\RpcWeb.dll" --config "%~dp0config.json" --port "%UNITY_RPC_PORT%" %*
) else (
    dotnet run --no-launch-profile --project "%~dp0WebServer\RpcWeb.csproj" -c Release -- --config "%~dp0config.json" --port "%UNITY_RPC_PORT%" %*
)
set "rpcExit=%errorlevel%"
pause
exit /b %rpcExit%
