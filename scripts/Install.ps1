#requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$GameDir,
    [string]$LoaderZip
)
. "$PSScriptRoot\Common.ps1"

$root = Get-GameRoot $GameDir -Installing
$source = Join-Path (Split-Path -Parent $PSScriptRoot) 'plugin'
$payload = @(Get-PluginFiles $source)
$destination = Get-SafePath $root $pluginDir
if (Test-Path -LiteralPath $destination) {
    throw "Destino existente. Remova a versao anterior antes de instalar: $destination"
}
if (Test-Path -LiteralPath (Get-SafePath $root 'BepInEx\plugins\MegaBonkMP.dll')) {
    throw 'Ja existe uma copia de MegaBonkMP.dll na raiz de plugins.'
}

$work = New-WorkDirectory
$createdDirs = [Collections.Generic.List[string]]::new()
$createdFiles = [Collections.Generic.List[string]]::new()
try {
    $copies = [ordered]@{}
    $directories = @()
    if ((Test-Path -LiteralPath (Get-SafePath $root 'winhttp.dll')) -or
        (Test-Path -LiteralPath (Get-SafePath $root 'BepInEx\core'))) {
        Assert-Loader794 $root
        Write-Output 'Reutilizando BepInEx 794 existente.'
        $directories += Get-SafePath $root 'BepInEx\plugins'
    } else {
        foreach ($name in $loaderDirs) {
            $path = Get-SafePath $root $name
            if (Test-Path -LiteralPath $path) { throw "Pasta de loader ja existente: $path" }
            $directories += $path
        }
        $loader = Expand-Loader794 $work $LoaderZip
        foreach ($file in Get-ChildItem -LiteralPath $loader -Recurse -File -Force) {
            $path = Get-SafePath $root $file.FullName.Substring($loader.Length + 1)
            if (Test-Path -LiteralPath $path) { throw "Arquivo ja existente: $path" }
            $copies.Add($path, $file.FullName)
        }
    }
    $directories += $destination
    foreach ($name in $payload) {
        $copies.Add((Join-Path $destination $name), (Join-Path $source $name))
    }

    foreach ($path in $directories) {
        if (![IO.Directory]::Exists($path)) {
            $null = [IO.Directory]::CreateDirectory($path)
            $createdDirs.Add($path)
        }
    }
    foreach ($copy in $copies.GetEnumerator()) {
        [IO.File]::Copy($copy.Value, $copy.Key, $false)
        $createdFiles.Add($copy.Key)
    }
    $null = Get-PluginFiles $destination
    Write-Output "MegaBonkMP instalado: $destination"
} catch {
    foreach ($path in $createdFiles) { [IO.File]::Delete($path) }
    Remove-EmptyDirectories $createdDirs.ToArray()
    throw
} finally {
    [IO.Directory]::Delete($work, $true)
}
