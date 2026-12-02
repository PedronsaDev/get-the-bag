param([string]$ProjectPath = (Split-Path $PSScriptRoot -Parent))

$ErrorActionPreference = 'Stop'
$projectRoots = @(
    (Join-Path $ProjectPath 'Assets/_Project/Scripts'),
    (Join-Path $ProjectPath 'Assets/_Project/Tests')
)

$assemblies = @{}
$guidNames = @{}

# Collect GUIDs of all asmdefs in Assets/ so external plugin GUID refs can be distinguished from dangling GUIDs.
$allKnownGuids = @{}
foreach ($metaFile in Get-ChildItem -LiteralPath (Join-Path $ProjectPath 'Assets') -Recurse -Filter '*.asmdef.meta') {
    $metaText = Get-Content -LiteralPath $metaFile.FullName -Raw
    if ($metaText -match '(?m)^guid: (\w+)') { $allKnownGuids[$Matches[1]] = $metaFile.FullName }
}

foreach ($root in $projectRoots) {
    if (-not (Test-Path -LiteralPath $root)) { continue }
    foreach ($file in Get-ChildItem -LiteralPath $root -Recurse -Filter '*.asmdef') {
        $definition = Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json
        if ($assemblies.ContainsKey($definition.name)) { throw "Duplicate assembly: $($definition.name)" }
        $assemblies[$definition.name] = $definition
        $meta = Get-Content -LiteralPath ($file.FullName + '.meta') -Raw
        if ($meta -match '(?m)^guid: (\w+)') { $guidNames[$Matches[1]] = $definition.name }
    }
}

$graph = @{}
foreach ($name in $assemblies.Keys) {
    $graph[$name] = @()
    $isTestOrEditor = ($name -like '*.Editor') -or ($name -like '*.Tests.*')
    foreach ($reference in $assemblies[$name].references) {
        $dependency = $reference
        if ($reference.StartsWith('GUID:')) {
            $guid = $reference.Substring(5)
            if ($guidNames.ContainsKey($guid)) {
                $dependency = $guidNames[$guid]
            }
            elseif (-not $allKnownGuids.ContainsKey($guid)) {
                throw "Unresolved GUID reference: $name -> $reference"
            }
            else {
                continue
            }
        }
        if ($dependency -and $assemblies.ContainsKey($dependency)) {
            $graph[$name] += $dependency
            if (-not $isTestOrEditor -and $dependency -like '*.Editor') {
                throw "Runtime assembly $name references editor assembly $dependency"
            }
        }
        elseif ($reference.StartsWith('Project.')) { throw "Unknown custom assembly: $name -> $reference" }
    }
}

# State 1 is being visited; state 2 has already passed its dependency checks.
$states = @{}
function Visit-Assembly([string]$Name, [string[]]$Route) {
    if ($states[$Name] -eq 1) { throw "Assembly cycle: $(($Route + $Name) -join ' -> ')" }
    if ($states[$Name] -eq 2) { return }
    $states[$Name] = 1
    foreach ($dependency in $graph[$Name]) { Visit-Assembly $dependency ($Route + $Name) }
    $states[$Name] = 2
}
foreach ($name in $assemblies.Keys) { Visit-Assembly $name @() }

foreach ($name in @('Project.AI', 'Project.Combat', 'Project.Loot', 'Project.Match', 'Project.Player')) {
    if (-not $graph.ContainsKey($name)) { continue }
    foreach ($dependency in $graph[$name]) {
        if ($dependency -in @('Project.Bootstrap', 'Project.Game')) {
            throw "Gameplay must not depend on application startup: $name -> $dependency"
        }
    }
}

Write-Output "PASS: $($assemblies.Count) custom assemblies (including tests); no cycles, dangling GUIDs, unknown Project references, runtime-to-editor references or gameplay-to-bootstrap references."
Write-Output 'External/package references are checked by Unity compilation.'
