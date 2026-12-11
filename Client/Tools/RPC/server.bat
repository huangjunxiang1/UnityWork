@echo off
setlocal
set "UNITY_RPC_PORT=8888"
title Unity RPC - Server
if exist "%~dp0bin\server\RpcServer.dll" (
    dotnet "%~dp0bin\server\RpcServer.dll" --config "%~dp0config.json" --port "%UNITY_RPC_PORT%" %*
) else (
    dotnet run --no-launch-profile --project "%~dp0RpcServer\RpcServer.csproj" -c Release -- --config "%~dp0config.json" --port "%UNITY_RPC_PORT%" %*
)
set "rpcExit=%errorlevel%"
pause
exit /b %rpcExit%
