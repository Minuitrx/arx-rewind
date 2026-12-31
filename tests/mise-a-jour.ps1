# Vérifie le parcours réel : l'agent tourne, une version plus récente existe sur GitHub, elle s'installe et l'agent revient.
param([Parameter(Mandatory)][string]$Expected)
$ErrorActionPreference = 'Stop'
$app = "$env:LOCALAPPDATA\ArxRewindApp\current"
$logs = "$env:LOCALAPPDATA\ArxRewind\journaux"

function Installed { ([xml](Get-Content "$app\sq.version")).package.metadata.version }
function Show-Logs { Get-ChildItem $logs -ErrorAction SilentlyContinue | ForEach-Object { "--- $($_.Name)"; Get-Content $_.FullName -Encoding UTF8 } }

try {
    if ((Installed) -ne '0.0.1') { throw "Version de départ inattendue : $(Installed)" }
    $agent = Start-Process "$app\ArxRewind.exe" -ArgumentList '--demarrage' -PassThru
    Start-Sleep 3
    if ($agent.HasExited) { throw "L'agent ne démarre pas" }

    $check = Start-Process "$app\ArxRewind.exe" -ArgumentList '--chercher-maj' -PassThru -Wait
    if ($check.ExitCode -ne 1) { throw "Mise à jour non trouvée (code $($check.ExitCode))" }
    '[ OK ] Nouvelle version trouvée et téléchargée'

    Start-Process "$app\ArxRewind.exe" -ArgumentList '--installer-maj', $agent.Id
    Start-Sleep 1
    Start-Process "$app\ArxRewind.exe" -ArgumentList '--quitter' -Wait

    $limit = (Get-Date).AddSeconds(60)
    do {
        Start-Sleep 1
        $running = Get-Process ArxRewind -ErrorAction SilentlyContinue | Where-Object Id -ne $agent.Id
        $version = try { Installed } catch { '' }
    } until (($version -eq $Expected -and $running) -or (Get-Date) -gt $limit)
    if ($version -ne $Expected) { throw "Version installée : $version, attendue : $Expected" }
    "[ OK ] Version $version installée"
    if (-not $running) { throw "L'agent n'a pas redémarré" }
    '[ OK ] Agent relancé'
    Start-Sleep 3
    Start-Process "$app\ArxRewind.exe" -ArgumentList '--quitter' -Wait
}
finally { Show-Logs }
