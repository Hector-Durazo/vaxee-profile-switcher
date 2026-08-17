$ErrorActionPreference = 'Stop'

$executablePath = Join-Path $PSScriptRoot 'VaxeeProfileSwitcher.exe'
if (-not (Test-Path -LiteralPath $executablePath -PathType Leaf)) {
    throw "Published executable not found: $executablePath"
}

& $executablePath watch
exit $LASTEXITCODE
