# Export exact Unity serialization field layouts from Against the Storm's Managed DLLs
# Output: data\unity_schema.json (UTF-8)

$ErrorActionPreference = 'Stop'

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$rootDir = Split-Path -Parent $scriptDir
$dataDir = Join-Path $rootDir 'data'
if (-not (Test-Path $dataDir)) {
    New-Item -ItemType Directory -Path $dataDir -Force | Out-Null
}

function Find-GameManagedDir {
    $candidates = New-Object 'System.Collections.Generic.List[string]'
    if ($env:ATS_GAME_DIR) {
        $candidates.Add((Join-Path $env:ATS_GAME_DIR 'Against the Storm_Data\Managed'))
    }
    try {
        $steamPath = (Get-ItemProperty -Path 'HKCU:\Software\Valve\Steam' -Name 'SteamPath' -ErrorAction SilentlyContinue).SteamPath
        if ($steamPath) {
            $steamNorm = $steamPath -replace '/', '\'
            $candidates.Add((Join-Path $steamNorm 'steamapps\common\Against the Storm\Against the Storm_Data\Managed'))
            $vdfPath = Join-Path $steamNorm 'steamapps\libraryfolders.vdf'
            if (Test-Path $vdfPath) {
                $vdf = Get-Content -Path $vdfPath -Raw -Encoding UTF8
                foreach ($m in [regex]::Matches($vdf, '"path"\s+"([^"]+)"')) {
                    $lib = $m.Groups[1].Value -replace '\\\\', '\'
                    $candidates.Add((Join-Path $lib 'steamapps\common\Against the Storm\Against the Storm_Data\Managed'))
                }
            }
        }
    } catch {}
    foreach ($drv in [System.IO.DriveInfo]::GetDrives()) {
        if ($drv.DriveType -ne 'Fixed') { continue }
        $r = $drv.RootDirectory.FullName
        $candidates.Add((Join-Path $r 'Steam\steamapps\common\Against the Storm\Against the Storm_Data\Managed'))
        $candidates.Add((Join-Path $r 'SteamLibrary\steamapps\common\Against the Storm\Against the Storm_Data\Managed'))
        $candidates.Add((Join-Path $r 'Program Files (x86)\Steam\steamapps\common\Against the Storm\Against the Storm_Data\Managed'))
    }
    foreach ($c in $candidates) {
        if ($c -and (Test-Path (Join-Path $c 'Assembly-CSharp.dll'))) { return $c }
    }
    return $null
}

$managedDir = Find-GameManagedDir
if (-not $managedDir) {
    throw "Could not auto-detect Against the Storm install directory. Set ATS_GAME_DIR env var to your game folder."
}
Write-Host ("Detected Managed dir: " + $managedDir) -ForegroundColor Cyan

$seen = New-Object 'System.Collections.Generic.HashSet[string]'
$resolver = [System.ResolveEventHandler]{
    param($s, $e)
    $short = ($e.Name -split ',')[0]
    if (-not $seen.Add($short)) { return $null }
    $p = Join-Path $managedDir ($short + '.dll')
    if (Test-Path $p) {
        return [System.Reflection.Assembly]::LoadFile($p)
    }
    return $null
}
[System.AppDomain]::CurrentDomain.add_AssemblyResolve($resolver)

$asmCSharp = [System.Reflection.Assembly]::LoadFile((Join-Path $managedDir 'Assembly-CSharp.dll'))
$asmSirenix = [System.Reflection.Assembly]::LoadFile((Join-Path $managedDir 'Sirenix.Serialization.dll'))
$asmUnityCore = [System.Reflection.Assembly]::LoadFile((Join-Path $managedDir 'UnityEngine.CoreModule.dll'))

# Preload Unity.InputSystem if available
$inputSysPath = Join-Path $managedDir 'Unity.InputSystem.dll'
$asmInputSys = if (Test-Path $inputSysPath) { [System.Reflection.Assembly]::LoadFile($inputSysPath) } else { $null }

$allTypesMap = New-Object 'System.Collections.Generic.Dictionary[string, System.Type]'
foreach ($asm in @($asmCSharp, $asmSirenix, $asmUnityCore, $asmInputSys)) {
    if (-not $asm) { continue }
    $ts = try { $asm.GetTypes() } catch [System.Reflection.ReflectionTypeLoadException] { $_.Exception.Types | Where-Object { $_ -ne $null } }
    foreach ($t in $ts) {
        if ($t -and $t.FullName -and -not $allTypesMap.ContainsKey($t.FullName)) {
            $allTypesMap[$t.FullName] = $t
        }
    }
}

function Has-SerializeField($field) {
    try {
        foreach ($a in $field.GetCustomAttributesData()) {
            if ($a.AttributeType.Name -eq 'SerializeField' -or $a.AttributeType.FullName -eq 'UnityEngine.SerializeField') {
                return $true
            }
        }
    } catch {}
    return $false
}

function Is-UnityObject($t) {
    $cur = $t
    while ($cur) {
        if ($cur.FullName -eq 'UnityEngine.Object') { return $true }
        $cur = $cur.BaseType
    }
    return $false
}

function Is-UnityPrimitiveStruct($t) {
    $names = @(
        'UnityEngine.Color', 'UnityEngine.Color32',
        'UnityEngine.Vector2', 'UnityEngine.Vector3', 'UnityEngine.Vector4',
        'UnityEngine.Vector2Int', 'UnityEngine.Vector3Int',
        'UnityEngine.Rect', 'UnityEngine.Bounds', 'UnityEngine.Quaternion',
        'UnityEngine.AnimationCurve', 'UnityEngine.Gradient'
    )
    return $names -contains $t.FullName
}

function Is-PrimitiveType($t) {
    $names = @(
        'System.Boolean', 'System.Byte', 'System.SByte',
        'System.Int16', 'System.UInt16', 'System.Int32', 'System.UInt32',
        'System.Int64', 'System.UInt64', 'System.Single', 'System.Double',
        'System.String', 'System.Char'
    )
    return $names -contains $t.FullName
}

function Is-UnitySerializedField($field) {
    if ($field.IsStatic -or $field.IsLiteral -or $field.IsInitOnly -or $field.IsNotSerialized) {
        return $false
    }
    # Check NonSerialized attribute explicitly
    try {
        foreach ($a in $field.GetCustomAttributesData()) {
            if ($a.AttributeType.Name -eq 'NonSerializedAttribute') { return $false }
        }
    } catch {}
    if (-not ($field.IsPublic -or (Has-SerializeField $field))) {
        return $false
    }
    # Unity does not serialize dictionaries or System.Object or interfaces or delegates
    # Also Unity does not serialize abstract non-UnityObject classes or arrays/lists of them (they require [SerializeReference] or Odin)
    $ft = $field.FieldType
    if ($ft.IsInterface -or $ft.IsPointer -or $ft.IsAbstract) {
        if (-not (Is-UnityObject $ft)) { return $false }
    }
    if ($ft.IsArray) {
        $elem = $ft.GetElementType()
        if (($elem.IsAbstract -or $elem.IsInterface) -and -not (Is-UnityObject $elem)) { return $false }
    }
    if ($ft.FullName -eq 'System.Object') { return $false }
    if ($ft.IsGenericType) {
        $gd = $ft.GetGenericTypeDefinition().FullName
        if ($gd -eq 'System.Collections.Generic.List`1') {
            $elem = $ft.GetGenericArguments()[0]
            if (($elem.IsAbstract -or $elem.IsInterface) -and -not (Is-UnityObject $elem)) { return $false }
            return $true
        }
        return $false
    }
    return $true
}

$schema = [ordered]@{}
$visited = New-Object 'System.Collections.Generic.HashSet[string]'
$queue = New-Object 'System.Collections.Generic.Queue[System.Type]'

function Enqueue-Type($t, [bool]$forceTopLevel = $false) {
    if (-not $t -or -not $t.FullName) { return }
    if (-not $forceTopLevel -and (Is-UnityObject $t)) { return }
    if (Is-PrimitiveType $t) { return }
    if (Is-UnityPrimitiveStruct $t) { return }
    if ($t.IsEnum) { return }
    if ($t.IsArray -or $t.IsGenericType) { return }
    if ($visited.Add($t.FullName)) {
        $queue.Enqueue($t)
    }
}

function Describe-FieldType($ft) {
    if ($ft.IsArray) {
        $elem = $ft.GetElementType()
        $elemDesc = Describe-FieldType $elem
        return [ordered]@{ kind = 'array'; elem = $elemDesc }
    }
    if ($ft.IsGenericType -and $ft.GetGenericTypeDefinition().FullName -eq 'System.Collections.Generic.List`1') {
        $elem = $ft.GetGenericArguments()[0]
        $elemDesc = Describe-FieldType $elem
        return [ordered]@{ kind = 'array'; elem = $elemDesc }
    }
    if ($ft.IsEnum) {
        $underlying = [System.Enum]::GetUnderlyingType($ft).Name
        return [ordered]@{ kind = 'enum'; type = $ft.FullName; underlying = $underlying }
    }
    if (Is-UnityObject $ft) {
        return [ordered]@{ kind = 'pptr'; type = $ft.FullName }
    }
    if (Is-PrimitiveType $ft) {
        return [ordered]@{ kind = 'primitive'; type = $ft.Name }
    }
    if (Is-UnityPrimitiveStruct $ft) {
        return [ordered]@{ kind = 'unity_struct'; type = $ft.FullName }
    }
    # Inline serializable class/struct
    Enqueue-Type $ft
    return [ordered]@{ kind = 'inline_struct'; type = $ft.FullName }
}

$targetClassNames = @(
    'Eremite.Model.GoodModel',
    'Eremite.Model.GoodCategoryModel',
    'Eremite.Model.ModelTag',
    'Eremite.Model.RaceModel',
    'Eremite.Model.NeedModel',
    'Eremite.Model.NeedCategoryModel',
    'Eremite.Model.ResolveEffectModel',
    'Eremite.Model.Needs.NeedPresentationModel',
    'Eremite.Model.WaterModel',
    'Eremite.Buildings.RecipeGradeModel',
    'Eremite.Buildings.BuildingCategoryModel',
    'Eremite.Buildings.BuildingTagModel',
    'Eremite.Buildings.BuildingRainpunkModel',
    'Eremite.Buildings.WorkshopModel',
    'Eremite.Buildings.WorkshopRecipeModel',
    'Eremite.Buildings.CampModel',
    'Eremite.Buildings.CampRecipeModel',
    'Eremite.Buildings.GathererHutModel',
    'Eremite.Buildings.GathererHutRecipeModel',
    'Eremite.Buildings.FarmModel',
    'Eremite.Buildings.FarmRecipeModel',
    'Eremite.Buildings.MineModel',
    'Eremite.Buildings.MineRecipeModel',
    'Eremite.Buildings.FishingHutModel',
    'Eremite.Buildings.FishingHutRecipeModel',
    'Eremite.Buildings.RainCatcherModel',
    'Eremite.Buildings.RainCatcherRecipeModel',
    'Eremite.Buildings.InstitutionModel',
    'Eremite.Buildings.InstitutionRecipeModel',
    'Eremite.Buildings.HouseModel',
    'Eremite.Buildings.BlightPostModel',
    'Eremite.Buildings.ExtractorModel',
    'Eremite.Buildings.CollectorModel',
    'Eremite.Buildings.CollectorRecipeModel',
    'Eremite.Buildings.RelicModel',
    'Eremite.Model.GoodsSetTable',
    'Eremite.Model.SimpleSeasonalEffectModel',
    'Eremite.Model.ConditionalSeasonalEffectModel',
    'Eremite.Model.NaturalResourceModel',
    'Eremite.Model.ResourceDepositModel',
    'Eremite.Model.OreModel',
    'Eremite.Model.LakeModel',
    'Eremite.Model.SpringModel',
    'Eremite.WorldMap.BiomeModel',
    'Eremite.Model.NaturalResourcesContainer',
    'Eremite.Model.DepositsContainer',
    'Eremite.Model.OreContainer',
    'Eremite.Model.SpringsContainer',
    'Eremite.Model.Orders.OrderModel',
    'Eremite.Model.Orders.OrderTierModel',
    'Eremite.Model.EffectModel',
    'Eremite.Model.Effects.GoodsEffectModel',
    'Eremite.Model.Effects.GoodsRawProductionEffectModel',
    'Eremite.Model.Effects.GoodsPerMinEffectModel',
    'Eremite.Model.Effects.BuildingProductionEffectModel',
    'Eremite.Model.Effects.BuildingEffectModel',
    'Eremite.Model.Effects.BaseBuildingEffectModel',
    'Eremite.Model.Effects.HookedEffectModel',
    'Eremite.Model.Effects.CompositeEffectModel',
    'Eremite.Model.ProfessionModel',
    'Eremite.Model.LabelModel'
)

foreach ($cn in $targetClassNames) {
    if ($allTypesMap.ContainsKey($cn)) {
        Enqueue-Type $allTypesMap[$cn] $true
    } else {
        Write-Warning "Type not found: $cn"
    }
}

while ($queue.Count -gt 0) {
    $t = $queue.Dequeue()
    $chain = @()
    $cur = $t
    while ($cur -and $cur.FullName -ne 'UnityEngine.ScriptableObject' -and $cur.FullName -ne 'UnityEngine.Object' -and $cur.FullName -ne 'System.Object' -and $cur.FullName -ne 'System.ValueType') {
        $chain = ,$cur + $chain
        $cur = $cur.BaseType
    }
    $fieldList = @()
    foreach ($c in $chain) {
        $flags = [System.Reflection.BindingFlags]'Public,NonPublic,Instance,DeclaredOnly'
        foreach ($f in $c.GetFields($flags)) {
            if (Is-UnitySerializedField $f) {
                $desc = Describe-FieldType $f.FieldType
                $entry = [ordered]@{
                    name = $f.Name
                    owner = $c.Name
                }
                foreach ($k in $desc.Keys) { $entry[$k] = $desc[$k] }
                $fieldList += $entry
            }
        }
    }
    $schema[$t.FullName] = $fieldList
}

$outPath = Join-Path $dataDir 'unity_schema.json'
$json = $schema | ConvertTo-Json -Depth 16
[System.IO.File]::WriteAllText($outPath, $json, [System.Text.UTF8Encoding]::new($false))
Write-Output ("Exported schema for " + $schema.Count + " types -> " + $outPath + " (" + (Get-Item $outPath).Length + " bytes)")
