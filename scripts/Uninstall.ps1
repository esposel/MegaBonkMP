#requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$GameDir,
    [switch]$RemoveLoader,
    [string]$LoaderZip
)
. "$PSScriptRoot\Common.ps1"

$root = Get-GameRoot $GameDir
$destination = Get-SafePath $root $pluginDir
$targets = @()
$directories = @()
if (Test-Path -LiteralPath $destination) {
    # Nao remova uma instalacao manual do plugin ou DLLs alteradas.
    $payload = @(Get-PluginFiles $destination)
    foreach ($name in $payload) { $targets += Join-Path $destination $name }
    $directories += $destination
} elseif (!$RemoveLoader) {
    Write-Output 'MegaBonkMP nao esta instalado na pasta gerenciada.'
    return
}

if ($RemoveLoader) {
    # Tambem cobre uma extracao manual do ZIP oficial, mesmo sem o plugin.
    Assert-Loader794 $root
    foreach ($relative in 'BepInEx\plugins', 'BepInEx\patchers', $pluginDir) {
        $path = Get-SafePath $root $relative
        if (![IO.Directory]::Exists($path)) { continue }
        foreach ($item in Get-ChildItem -LiteralPath $path -Force) {
            if ($item.FullName -ne $destination -and $item.FullName -notin $targets) {
                throw "Outro mod ou arquivo encontrado: $($item.FullName). Remova apenas o plugin sem -RemoveLoader."
            }
        }
    }
    $work = New-WorkDirectory
    try {
        $loader = Expand-Loader794 $work $LoaderZip
        foreach ($file in Get-ChildItem -LiteralPath $loader -Recurse -File -Force) {
            $path = Get-SafePath $root $file.FullName.Substring($loader.Length + 1)
            if (![IO.File]::Exists($path) -or
                (Get-FileHash -LiteralPath $path).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) {
                throw "Loader alterado ou incompleto. Nada removido: $path"
            }
            $targets += $path
        }
        $directories = @($loaderDirs | ForEach-Object { Get-SafePath $root $_ }) + $directories
    } finally {
        [IO.Directory]::Delete($work, $true)
    }
}

# Mova no mesmo volume para poder desfazer se um arquivo estiver em uso.
$trash = Join-Path $root ('.MegaBonkMP-' + [guid]::NewGuid())
$null = [IO.Directory]::CreateDirectory($trash)
$moved = [ordered]@{}
try {
    foreach ($path in $targets) {
        $backup = Join-Path $trash ([string]$moved.Count)
        [IO.File]::Move($path, $backup)
        $moved.Add($path, $backup)
    }
} catch {
    foreach ($entry in $moved.GetEnumerator()) { [IO.File]::Move($entry.Value, $entry.Key) }
    [IO.Directory]::Delete($trash, $false)
    throw
}
foreach ($backup in $moved.Values) { [IO.File]::Delete($backup) }
[IO.Directory]::Delete($trash, $false)
Remove-EmptyDirectories $directories
Write-Output 'Remocao concluida. Arquivos externos ao pacote foram preservados.'
