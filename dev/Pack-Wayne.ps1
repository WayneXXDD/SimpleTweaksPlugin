# Run after a clean Release build of SimpleTweaksPlugin.csproj.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{40}$')][string]$SourceCommit,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$name = 'WayneSimpleTweaks'
$release = Join-Path $PSScriptRoot '../bin/Release'
$manifest = Get-Content -LiteralPath "$release/$name.json" -Raw | ConvertFrom-Json -AsHashtable
$dll = [Reflection.AssemblyName]::GetAssemblyName("$release/$name.dll")
if ($manifest.InternalName -cne $name -or $dll.Name -cne $name -or
    $manifest.AssemblyVersion -cne $dll.Version.ToString() -or $manifest.DalamudApiLevel -ne 15) {
    throw 'Unexpected assembly or manifest.'
}
$raw = 'https://raw.githubusercontent.com/WayneXXDD/SimpleTweaksPlugin'
$manifest.IsTestingExclusive = $false
$manifest.Tags = @('tweaks','utility','WayneXXDD')
$manifest.LastUpdate = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
$manifest.IconUrl = "$raw/$SourceCommit/images/icon.png"
$manifest.DownloadLinkInstall = "$raw/plugin-repo/plugins/$name/latest.zip"
$manifest.DownloadLinkUpdate = $manifest.DownloadLinkInstall
$text = ConvertTo-Json -InputObject $manifest -Depth 16
$utf8 = [Text.UTF8Encoding]::new($false)
$out = [IO.Path]::GetFullPath($OutputDirectory)
$plugin = [IO.Directory]::CreateDirectory("$out/plugins/$name").FullName
$zipPath = "$plugin/latest.zip"
$archive = [IO.Compression.ZipFile]::Open($zipPath,[IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($path in @("$name.dll","$name.deps.json",'KamiToolKit.dll','LICENSE','Decorations/xmashat.png','images/icon.png')) {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,"$release/$path",$path)
    }
    foreach ($image in Get-ChildItem -LiteralPath "$release/TweakPreviews" -Filter '*.png' -File | Sort-Object Name) {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$image.FullName,"TweakPreviews/$($image.Name)")
    }
    $writer = [IO.StreamWriter]::new($archive.CreateEntry("$name.json").Open(),$utf8)
    try { $writer.Write($text) } finally { $writer.Dispose() }
} finally { $archive.Dispose() }
$report = [ordered]@{
    InternalName = $name
    AssemblyVersion = $manifest.AssemblyVersion
    SourceCommit = $SourceCommit
    DllSha256 = (Get-FileHash -LiteralPath "$release/$name.dll" -Algorithm SHA256).Hash
    ZipSha256 = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
    Dalamud = '15.0.5.0'
}
[IO.File]::WriteAllText("$out/build-manifest.json",(ConvertTo-Json -InputObject @($manifest) -Depth 16) + [char]10,$utf8)
[IO.File]::WriteAllText("$out/validation-report.json",($report | ConvertTo-Json) + [char]10,$utf8)
$report
