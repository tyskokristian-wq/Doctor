@echo off
REM Builds (Debug) and runs the application.
powershell -NoProfile -ExecutionPolicy Bypass -Command "dotnet run --project '%~dp0src\PCDoctorPro.App\PCDoctorPro.App.csproj' -c Debug -- %*"
pause
