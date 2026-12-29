param([switch]$Publish, [string]$DotNet)
$ErrorActionPreference = 'Stop'
$choices = @($DotNet, "$env:ProgramFiles\dotnet\dotnet.exe",
             "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe",
             (Get-Command dotnet.exe -ErrorAction SilentlyContinue).Source,
             "$env:USERPROFILE\.workbuddy\binaries\dotnet\dotnet.exe")
$exe = $choices | Where-Object { $_ -and (Test-Path -LiteralPath $_) -and (& $_ --list-sdks | Select-String '^8\.') } | Select-Object -First 1
if (!$exe) { throw 'Install .NET SDK 8 or pass -DotNet <path-to-dotnet.exe>.' }
Push-Location $PSScriptRoot
try {
    & $exe build DropBridge2.sln -c Release
    if ($LASTEXITCODE) { throw 'Build failed' }
    & $exe test DropBridge2.sln -c Release --no-build
    if ($LASTEXITCODE) { throw 'Tests failed' }
    if ($Publish) {
        & $exe publish src/DropBridge2/DropBridge2.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=false -p:DebugType=None -p:DebugSymbols=false -o publish/2.8.0-win-x64
        if ($LASTEXITCODE) { throw 'Publish failed' }
    }
}
finally {
    Pop-Location
}
