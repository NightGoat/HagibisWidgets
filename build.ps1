$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
dotnet build Hagibis.csproj -c Release -p:UseSharedCompilation=false
if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
Copy-Item -Path .\bin\Release\net48\*.dll,.\bin\Release\net48\Hagibis.exe.config,.\bin\Release\net48\Hagibis.exe -Destination $PSScriptRoot -Force
