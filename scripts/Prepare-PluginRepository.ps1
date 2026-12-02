#Requires -Version 7.0
param([Parameter(Mandatory)][string]$PackagePath)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskZip = [IO.Compression.ZipFile]::OpenRead($PackagePath)
try {
    $taskManifestEntry = $taskZip.GetEntry('TreasureKeeperGlobal.json')
    if ($null -eq $taskManifestEntry) { throw 'Runtime archive is missing its root manifest.' }
    $taskReader = [IO.StreamReader]::new($taskManifestEntry.Open())
    try { $taskManifest = $taskReader.ReadToEnd() | ConvertFrom-Json -AsHashtable } finally { $taskReader.Dispose() }
} finally { $taskZip.Dispose() }
$taskVersion = [string]$taskManifest.AssemblyVersion
if ($taskVersion -notmatch '^\d+\.\d+\.\d+\.0$' -or $taskManifest.InternalName -ne 'TreasureKeeperGlobal' -or $taskManifest.DalamudApiLevel -ne 15) {
    throw 'Invalid plugin version, identity or Dalamud API level.'
}
$taskTag = 'v' + $taskVersion.Substring(0, $taskVersion.Length - 2)
$taskRepo = 'https://github.com/wenwen-ff14/TreasureKeeperGlobal'
if ($taskManifest.RepoUrl -ne $taskRepo) { throw 'Packaged repository URL does not match.' }
$taskAsset = "TreasureKeeperGlobal-$taskVersion-api15.zip"
if ([IO.Path]::GetFileName($PackagePath) -ne $taskAsset) { throw 'Unexpected runtime package filename.' }
$taskUrl = "$taskRepo/releases/download/$taskTag/$taskAsset"
$taskManifest.DownloadLinkInstall = $taskUrl
$taskManifest.DownloadLinkUpdate = $taskUrl
$taskManifest.DownloadLinkTesting = $taskUrl
$taskManifest.IsHide = $false
$taskManifest.IsTestingExclusive = $false
$taskManifest.LastUpdate = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
$taskManifest.Changelog = 'v1.0.0 正式發布，重建倉庫並同步統一插件庫。G18 Vault Oneiron 對應國際服區域 1279，可自動補錄與丟棄；新增 G18 外場寶箱清單（Living Memory）；清單改以國際服客戶端重建並併入 63 項庫內取得補錄；介面全面改版為 App 風格（含設定集側欄卡片），新增「只看未勾選」篩選；繁中名稱改由繁中客戶端資料提供；補充物品搜尋與勾選存檔更省效能。'
$taskJson = ConvertTo-Json -InputObject @($taskManifest) -Depth 10
[IO.File]::WriteAllText((Join-Path $taskRoot 'pluginmaster.json'), $taskJson + "`n", [Text.UTF8Encoding]::new($false))
& (Join-Path $PSScriptRoot 'Verify-PluginRepository.ps1')


