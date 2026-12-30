#Requires -Version 7
<#
.SYNOPSIS  Builds and copies the app to a server.
#>
param(
    [Parameter(Mandatory)] [string] $Server,
    [int] $Retries = 3
)

function Copy-Build {
    param([string] $Source, [string] $Target)
    foreach ($file in Get-ChildItem -Path $Source -Recurse -File) {
        # Skip debug symbols
        if ($file.Extension -eq '.pdb') { continue }
        Write-Host "Copying $($file.Name) to $Target"
        Copy-Item -Path $file.FullName -Destination $Target -Force
    }
}

function Test-Server {
    param([string] $Name)
    return (Test-Connection -ComputerName $Name -Count 1 -Quiet)
}

if (-not (Test-Server $Server)) { throw "Server $Server does not answer" }
Copy-Build -Source ".\publish" -Target "\\$Server\apps\shop"
