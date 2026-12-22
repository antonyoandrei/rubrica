# Genera el MSIX para Microsoft Store. Los tres primeros valores salen de Partner Center:
# tu app > Administración de productos > Identidad del producto.
param(
    [Parameter(Mandatory)][string]$Name,
    [Parameter(Mandatory)][string]$Publisher,
    [Parameter(Mandatory)][string]$PublisherDisplayName,
    [string]$DisplayName = 'Rúbrica'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$work = Join-Path ([IO.Path]::GetTempPath()) ('rubrica-msix-' + [guid]::NewGuid().ToString('N'))
$files = Join-Path $work 'files'
function Invoke-Tool { param([string]$Exe, [string[]]$Arguments)
    $log = & $Exe @Arguments
    if ($LASTEXITCODE) { $log | Out-Host; throw "Ha fallado $(Split-Path $Exe -Leaf)" }
}
try {
    New-Item -ItemType Directory $files, "$work\tools" | Out-Null

    # Herramientas de empaquetado oficiales de Microsoft, desde NuGet.
    @'
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>
<ItemGroup><PackageReference Include="Microsoft.Windows.SDK.BuildTools" Version="10.0.26100.9457" GeneratePathProperty="true" /></ItemGroup></Project>
'@ | Set-Content "$work\tools\t.csproj" -Encoding utf8
    Invoke-Tool dotnet 'restore', "$work\tools\t.csproj"
    $sdk = (dotnet msbuild "$work\tools\t.csproj" -getProperty:PkgMicrosoft_Windows_SDK_BuildTools).Trim()
    $bin = (Get-ChildItem "$sdk\bin\*\x64\makeappx.exe" | Select-Object -Last 1).DirectoryName

    Copy-Item (Join-Path $root 'src') "$work\src" -Recurse -Exclude obj, bin
    Invoke-Tool dotnet 'build', "$work\src", '-c', 'Release', '-o', "$work\out"
    Copy-Item "$work\out\Rubrica.exe" $files
    Copy-Item "$PSScriptRoot\Assets" $files -Recurse
    Copy-Item "$root\LICENSE.md", "$root\THIRD-PARTY.md" $files

    # La Store reserva la cuarta cifra: siempre 0.
    $version = ([xml](Get-Content "$root\src\Rubrica.csproj" -Raw)).Project.PropertyGroup.Version + '.0'
    $manifest = [IO.File]::ReadAllText("$PSScriptRoot\AppxManifest.xml")
    $values = @{ Name = $Name; Publisher = $Publisher; Version = $version; DisplayName = $DisplayName; PublisherDisplayName = $PublisherDisplayName }
    foreach ($k in $values.Keys) { $manifest = $manifest.Replace("{{$k}}", [Security.SecurityElement]::Escape($values[$k])) }
    [IO.File]::WriteAllText("$files\AppxManifest.xml", $manifest)

    Invoke-Tool "$bin\makepri.exe" 'createconfig', '/cf', "$work\pri.xml", '/dq', 'es-ES', '/o'
    # Sin esto separa los iconos por escala en archivos que un MSIX único no carga.
    $config = [xml](Get-Content "$work\pri.xml" -Raw)
    $split = $config.resources.SelectSingleNode('packaging')
    if ($split) { [void]$split.ParentNode.RemoveChild($split); $config.Save("$work\pri.xml") }
    Invoke-Tool "$bin\makepri.exe" 'new', '/pr', $files, '/cf', "$work\pri.xml", '/mn', "$files\AppxManifest.xml", '/of', "$files\resources.pri", '/o'
    New-Item -ItemType Directory "$root\dist" -Force | Out-Null
    $msix = "$root\dist\Rubrica_$version`_x64.msix"
    Invoke-Tool "$bin\makeappx.exe" 'pack', '/d', $files, '/p', $msix, '/o'
    Get-Item $msix | Select-Object Name, Length
}
finally { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
