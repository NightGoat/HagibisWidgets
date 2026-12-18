$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
dotnet build Hagibis.csproj -c Release -p:UseSharedCompilation=false
if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
$output = Join-Path $PSScriptRoot 'bin\Release\net48'
$files = Get-ChildItem -Path "$output\*.dll","$output\Hagibis.exe.config"
$files += Get-Item -LiteralPath "$output\Hagibis.exe"
foreach ($file in $files) {
    $target = Join-Path $PSScriptRoot $file.Name
    if ((Test-Path -LiteralPath $target) -and
        (Get-FileHash -LiteralPath $target).Hash -eq (Get-FileHash -LiteralPath $file.FullName).Hash) {
        continue
    }
    Copy-Item -LiteralPath $file.FullName -Destination $target -Force
}
