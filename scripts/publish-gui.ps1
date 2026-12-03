#Requires -Version 7
<#
.SYNOPSIS
    Build the native GUI and deploy it to a folder outside the build tree.

.DESCRIPTION
    `dotnet publish` drops the exe into gui\WindowsGuiMcp.Native\bin\...\publish, which is
    a build artifact: `dotnet clean` wipes it, and a running instance locks the file so the
    next build fails with MSB3027. This script stops any running copy, rebuilds and copies
    the exe plus the language files to src\windows_gui_mcp\bin, which is where the MCP
    server looks for it next to its own package.

    src\windows_gui_mcp\bin is git-ignored (`[Bb]in/`), so the binary never enters history.

.PARAMETER OutputDir
    Deployment folder. Defaults to <repo>\src\windows_gui_mcp\bin.

.PARAMETER NoBuild
    Redeploy the existing publish output without rebuilding.

.EXAMPLE
    pwsh -File scripts\publish-gui.ps1

.EXAMPLE
    pwsh -File scripts\publish-gui.ps1 -OutputDir D:\Tools\WindowsGuiMcp
#>
[CmdletBinding()]
param(
    [string] $OutputDir = (Join-Path $PSScriptRoot '..\src\windows_gui_mcp\bin'),
    [switch] $NoBuild
)

$ErrorActionPreference = 'Stop'

$project = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\gui\WindowsGuiMcp.Native'))
$output = [System.IO.Path]::GetFullPath($OutputDir)
$publish = Join-Path $project 'bin\Release\net9.0-windows\win-x64\publish'

# A running copy keeps a handle on the exe, which makes the copy step fail.
Get-Process WindowsGuiMcp -ErrorAction SilentlyContinue | ForEach-Object {
    try {
        $_.Kill()
        $_.WaitForExit(5000) | Out-Null
    } catch {
        Write-Warning "cannot stop WindowsGuiMcp ($($_.Exception.Message))"
    }
}

if (-not $NoBuild) {
    Push-Location $project
    try {
        dotnet publish -c Release -r win-x64

        if ($LASTEXITCODE -ne 0) {
            throw "dotnet publish failed (exit $LASTEXITCODE)"
        }
    } finally {
        Pop-Location
    }
}

$source = Join-Path $publish 'WindowsGuiMcp.exe'

if (-not (Test-Path $source)) {
    throw "publish output missing: $source"
}

New-Item -ItemType Directory -Force -Path $output | Out-Null

Copy-Item $source $output -Force
Copy-Item (Join-Path $publish 'lang') $output -Recurse -Force

$deployed = Join-Path $output 'WindowsGuiMcp.exe'

'deployed {0} ({1:N0} bytes, built {2:HH:mm:ss})' -f $deployed,
    (Get-Item $deployed).Length,
    (Get-Item $deployed).LastWriteTime
