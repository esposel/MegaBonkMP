#requires -Version 5.1
[CmdletBinding(DefaultParameterSetName='Full')]
param(
    [string]$OutputPath,
    [string[]]$ExtraDll = @(),
    [Parameter(ParameterSetName='Installer')][switch]$WithInstaller,
    [Parameter(ParameterSetName='Nexus')][switch]$Nexus
)
. "$PSScriptRoot\Common.ps1"

if (!$OutputPath) {
    $name = if ($Nexus) { 'MegaBonkMP-Nexus.zip' }
            elseif ($WithInstaller) { 'MegaBonkMP-Installer.zip' }
            else { 'MegaBonkMP.zip' }
    $OutputPath = Join-Path "$PSScriptRoot\..\dist" $name
}
$outputZip = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
if ([IO.Path]::GetExtension($outputZip) -ne '.zip' -or [IO.Path]::GetFileName($outputZip) -eq 'loader.zip') {
    throw 'Informe um arquivo .zip diferente de loader.zip.'
}
$main = "$PSScriptRoot\..\src\MegaBonkMP\bin\Release\net6.0\MegaBonkMP.dll"
$work = New-WorkDirectory
try {
    if ($Nexus) {
        if ($ExtraDll.Count) { throw 'O pacote Nexus inclui apenas o plugin e o readme.txt.' }
        $root = $work
        [IO.File]::Copy("$PSScriptRoot\..\readme.txt", (Join-Path $root 'readme.txt'))
        $plugin = Join-Path $root $pluginDir
    } elseif ($WithInstaller) {
        $root = $work
        $scripts = [IO.Directory]::CreateDirectory((Join-Path $root 'scripts')).FullName
        foreach ($script in 'Common.ps1', 'Install.ps1', 'Uninstall.ps1') {
            [IO.File]::Copy((Join-Path $PSScriptRoot $script), (Join-Path $scripts $script))
        }
        $plugin = Join-Path $root 'plugin'
    } else {
        # A raiz do ZIP corresponde diretamente a pasta de Megabonk.exe.
        $root = Expand-Loader794 $work ''
        Assert-Loader794 $root
        $plugin = Join-Path $root $pluginDir
    }

    $null = [IO.Directory]::CreateDirectory($plugin)
    $files = foreach ($source in (@($main) + $ExtraDll)) {
        $item = Get-Item -LiteralPath $source -Force
        Assert-DllName $item.Name
        if ($item.PSIsContainer -or $item.FullName -match '\\(BepInEx\\(core|interop|unity-libs)|dotnet|[^\\]+_Data)\\') {
            throw "Dependencia nao permitida: $source"
        }
        $target = Join-Path $plugin $item.Name
        [IO.File]::Copy($item.FullName, $target, $false)
        @{ Name = $item.Name; Sha256 = (Get-FileHash -LiteralPath $target).Hash }
    }
    if (!$Nexus) {
        @{ Files = @($files) } | ConvertTo-Json -Depth 4 |
            Set-Content -LiteralPath (Join-Path $plugin $receipt) -Encoding UTF8
        $null = Get-PluginFiles $plugin
    }

    $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($outputZip))
    $temporaryZip = $outputZip + '.' + [guid]::NewGuid() + '.tmp'
    try {
        [IO.Compression.ZipFile]::CreateFromDirectory($root, $temporaryZip)
        if ([IO.File]::Exists($outputZip)) {
            [IO.File]::Replace($temporaryZip, $outputZip, [NullString]::Value)
        } else {
            [IO.File]::Move($temporaryZip, $outputZip)
        }
    } finally {
        [IO.File]::Delete($temporaryZip)
    }
    Write-Output "Pacote criado: $outputZip"
} finally {
    [IO.Directory]::Delete($work, $true)
}
