#requires -Version 5.1
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$gameHash = '4350A7AE25BA7AEC35677C213FDCEABBB638676BB00AB59131D7D9C37B6E3D9E'
$loaderHash = '0DB23E255F957D8C8E1EB5FA4C3A02487B14B9440EB2864ABF30E9EC76CA1F60'
$loaderUrl = 'https://builds.bepinex.dev/projects/bepinex_be/794/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794%2B54792c7.zip'
$loaderDirs = @('BepInEx', 'dotnet', 'BepInEx\core', 'BepInEx\patchers', 'BepInEx\plugins')
$pluginDir = 'BepInEx\plugins\MegaBonkMP'
$receipt = 'MegaBonkMP.install.json'

function New-WorkDirectory {
    $path = Join-Path ([IO.Path]::GetTempPath()) ('MegaBonkMP-' + [guid]::NewGuid())
    return [IO.Directory]::CreateDirectory($path).FullName
}

function Get-SafePath([string]$Root, [string]$Relative) {
    # Nao siga junctions ou links em caminhos que serao alterados.
    $path = $Root
    foreach ($part in $Relative.Split('\')) {
        if (!$part -or $part -in '.', '..' -or $part.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0) {
            throw "Caminho invalido: $Relative"
        }
        $path = Join-Path $path $part
        if (Test-Path -LiteralPath $path) {
            if ((Get-Item -Force -LiteralPath $path).Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Link ou junction nao permitido: $path"
            }
        }
    }
    return $path
}

function Get-GameRoot([string]$Directory, [switch]$Installing) {
    $root = (Get-Item -LiteralPath $Directory -Force).FullName
    $assembly = Get-SafePath $root 'GameAssembly.dll'
    if (![IO.File]::Exists($assembly)) { throw "GameAssembly.dll nao encontrado em $root" }
    # Uma atualizacao do jogo nao deve impedir a desinstalacao.
    if ($Installing -and (Get-FileHash -LiteralPath $assembly).Hash -ne $gameHash) {
        throw 'Build do jogo nao suportada (SHA256 de GameAssembly.dll divergente).'
    }
    return $root
}

function Assert-Loader794([string]$Root) {
    # Permite configuracoes personalizadas e nao exige rede para reutilizar o loader.
    $required = @{
        'winhttp.dll' = '0F39399EBA05DEA9419781187AE2A6B0555AFCDF1859F1319B6213BE7729013B'
        'dotnet\coreclr.dll' = '04377968C540F704AAE92ECB0EC9BBFD5FDDFE226DFCA30AA3EEB52006A44FD8'
        'BepInEx\core\BepInEx.Core.dll' = '8C3FF9591881426EB4A271CDD1969EEC5B7E3F29F164EE070FBDDAED18A465AF'
        'BepInEx\core\BepInEx.Unity.IL2CPP.dll' = 'E46B8D51D34F09317897AD0797302055E193C5FDAD7DD2CAC8710C41C28A76B7'
        'BepInEx\core\BepInEx.Preloader.Core.dll' = 'FB95E1CD0204F7D3335EAB98AF516F87383FB2ACA9ED2C637465ED1C967C1774'
    }
    foreach ($name in $required.Keys) {
        $path = Get-SafePath $Root $name
        if (![IO.File]::Exists($path) -or (Get-FileHash -LiteralPath $path).Hash -ne $required[$name]) {
            throw "Loader incompleto ou diferente do BepInEx IL2CPP x64 794: $name"
        }
    }
    if (![IO.File]::Exists((Get-SafePath $Root 'doorstop_config.ini'))) {
        throw 'doorstop_config.ini ausente.'
    }
}

function Expand-Loader794([string]$Work, [string]$Zip) {
    if (!$Zip) {
        $Zip = Join-Path (Split-Path -Parent $PSScriptRoot) 'loader.zip'
        if (![IO.File]::Exists($Zip)) {
            $Zip = Join-Path $Work 'loader.zip'
            $oldProtocol = [Net.ServicePointManager]::SecurityProtocol
            try {
                [Net.ServicePointManager]::SecurityProtocol = $oldProtocol -bor [Net.SecurityProtocolType]::Tls12
                Invoke-WebRequest -Uri $loaderUrl -UseBasicParsing -OutFile $Zip
            } finally {
                [Net.ServicePointManager]::SecurityProtocol = $oldProtocol
            }
        }
    }
    $Zip = (Get-Item -LiteralPath $Zip -Force).FullName
    $destination = Join-Path $Work 'loader'
    # Mantenha o ZIP aberto sem compartilhar escrita entre a verificacao e a extracao.
    $stream = [IO.File]::OpenRead($Zip)
    try {
        if ((Get-FileHash -InputStream $stream -Algorithm SHA256).Hash -ne $loaderHash) {
            throw "SHA256 invalido para o loader: $Zip"
        }
        [IO.Compression.ZipFile]::ExtractToDirectory($Zip, $destination)
    } finally {
        $stream.Dispose()
    }
    return $destination
}

function Assert-DllName([string]$Name) {
    if ($Name -notmatch '^[a-z0-9_][a-z0-9_. -]*\.dll\z' -or
        $Name -match '^(CON|PRN|AUX|NUL|COM\d|LPT\d)\.' -or
        $Name -match '^(GameAssembly|UnityPlayer|UnityCrashHandler.*|Assembly-CSharp.*|UnityEngine.*|Unity\..*|steam_api.*|winhttp|BepInEx.*|Il2CppInterop.*|Il2Cppmscorlib|0Harmony|coreclr)\.dll\z') {
        throw "DLL nao permitida no pacote: $Name"
    }
}

function Get-PluginFiles([string]$Directory) {
    $manifest = Get-SafePath $Directory $receipt
    $data = Get-Content -LiteralPath $manifest -Raw -Encoding UTF8 | ConvertFrom-Json
    $seen = @{}
    foreach ($file in $data.Files) {
        $name = [string]$file.Name
        Assert-DllName $name
        if ($seen.ContainsKey($name) -or $file.Sha256 -notmatch '^[0-9a-f]{64}\z') {
            throw "Manifesto invalido: $manifest"
        }
        $seen[$name] = $true
        $path = Get-SafePath $Directory $name
        if (![IO.File]::Exists($path) -or (Get-FileHash -LiteralPath $path).Hash -ne $file.Sha256) {
            throw "DLL alterada ou ausente, operacao cancelada: $path"
        }
        $name
    }
    if (!$seen.ContainsKey('MegaBonkMP.dll')) { throw "Plugin ausente no manifesto: $manifest" }
    $receipt
}

function Remove-EmptyDirectories([string[]]$Directories) {
    for ($i = $Directories.Count - 1; $i -ge 0; $i--) {
        $path = $Directories[$i]
        if ([IO.Directory]::Exists($path) -and [IO.Directory]::GetFileSystemEntries($path).Length -eq 0) {
            [IO.Directory]::Delete($path, $false)
        }
    }
}
