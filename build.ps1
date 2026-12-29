$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    dotnet publish PushToAI.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=None -o bin/publish
    if ($LASTEXITCODE) { throw 'Publish failed' }
    $test = Start-Process .\bin\publish\PushToAI.exe -ArgumentList '--selftest' -Wait -PassThru -WindowStyle Hidden
    if ($test.ExitCode -ne 0) { throw 'Self-test failed' }
    Copy-Item LICENSE, README.md, README.ja.md -Destination bin/publish -Force
    Write-Host 'Self-test passed. Run bin\publish\PushToAI.exe'
} finally {
    Pop-Location
}
