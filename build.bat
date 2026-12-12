@echo off
REM Baut eine eigenstaendige SonarMicLite.exe nach .\publish
REM Voraussetzung: .NET 8 SDK (https://dotnet.microsoft.com/download)
dotnet publish SonarMicLite.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
echo.
echo Fertig: publish\SonarMicLite.exe
pause
