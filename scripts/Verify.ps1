[CmdletBinding()]
param(
    [string]$DotnetExe = 'dotnet',
    [string]$GTFO_DIR = $env:GTFO_DIR,
    [string]$BuildOutputDirectory,
    [string]$HawCoreDll,
    [switch]$DisableEwcBridge
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($GTFO_DIR)) {
    $GTFO_DIR = 'C:\Program Files (x86)\Steam\steamapps\common\GTFO'
}
$GTFO_DIR = (Resolve-Path -LiteralPath $GTFO_DIR).Path
$env:GTFO_DIR = $GTFO_DIR
$repoRoot = Split-Path -Parent $projectRoot
if ([string]::IsNullOrWhiteSpace($HawCoreDll)) {
    $HawCoreDll = Join-Path $repoRoot 'core\HawCore\bin\Release\net6.0\HawCore.dll'
}
if (-not (Test-Path -LiteralPath $HawCoreDll -PathType Leaf)) {
    throw "Required HawCore build is missing: $HawCoreDll. Build core/HawCore first or pass -HawCoreDll."
}
$HawCoreDll = (Resolve-Path -LiteralPath $HawCoreDll).Path
$env:HAWCORE_DLL = $HawCoreDll
    $pluginProject = Join-Path $projectRoot 'GTFOCombatPanel.csproj'
    $testProject = Join-Path $projectRoot 'tests\GTFOCombatPanel.Smoke\GTFOCombatPanel.Smoke.csproj'
    if ([string]::IsNullOrWhiteSpace($BuildOutputDirectory)) { $BuildOutputDirectory = Join-Path $projectRoot 'bin\Release' }
    $BuildOutputDirectory = [IO.Path]::GetFullPath($BuildOutputDirectory)
    [IO.Directory]::CreateDirectory($BuildOutputDirectory) | Out-Null
    $pluginDll = Join-Path $BuildOutputDirectory 'GTFOCombatPanel.dll'
    $manifestPath = Join-Path $projectRoot 'Thunderstore\manifest.json'

foreach ($required in @(
    (Join-Path $GTFO_DIR 'BepInEx\core\BepInEx.Unity.IL2CPP.dll'),
    (Join-Path $GTFO_DIR 'BepInEx\interop\Modules-ASM.dll'),
    (Join-Path $GTFO_DIR 'BepInEx\interop\SNet_ASM.dll')
)) {
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) { throw "Required local GTFO assembly is missing: $required" }
}

Push-Location $projectRoot
try {
    Write-Host "GTFO_DIR=$GTFO_DIR"
    Write-Host "HawCoreDll=$HawCoreDll"
    $profileEwcDirectory = Join-Path $GTFO_DIR 'BepInEx\plugins\Dinorush-ExtraWeaponCustomization'
    $profileEwcDll = Join-Path $profileEwcDirectory 'ExtraWeaponCustomization.dll'
    if ($DisableEwcBridge) {
        $ewcDirectory = Join-Path $env:PI_SCRATCH_DIR ('ewc-disabled-' + [guid]::NewGuid().ToString('N'))
    }
    else {
        $ewcDirectory = $env:EWC_DIR
        if ([string]::IsNullOrWhiteSpace($ewcDirectory)) { $ewcDirectory = $profileEwcDirectory }
    }
    $selectedEwcDll = Join-Path $ewcDirectory 'ExtraWeaponCustomization.dll'
    if (-not $DisableEwcBridge -and (Test-Path -LiteralPath $profileEwcDll -PathType Leaf) -and -not (Test-Path -LiteralPath $selectedEwcDll -PathType Leaf)) {
        throw "EWC_DIR '$ewcDirectory' misses the EWC DLL installed beside the selected GTFO profile."
    }
    $env:EWC_DIR = $ewcDirectory
    Write-Host "EWC_DIR=$ewcDirectory; EWC_PRESENT=$(Test-Path -LiteralPath $selectedEwcDll); BRIDGE_DISABLED=$DisableEwcBridge"
    Write-Host 'Building against the installed GTFO BepInEx and Interop assemblies...'
    $outputPath = $BuildOutputDirectory.TrimEnd('\') + '\'
    & $DotnetExe build $pluginProject --configuration Release --verbosity minimal "-p:GTFO_DIR=$GTFO_DIR" "-p:EWC_DIR=$ewcDirectory" "-p:HawCoreDll=$HawCoreDll" "-p:OutputPath=$outputPath"
    if ($LASTEXITCODE -ne 0) { throw "Plugin build failed with exit code $LASTEXITCODE" }
    if (-not (Test-Path -LiteralPath $pluginDll -PathType Leaf)) { throw "Build did not produce $pluginDll" }
    & (Join-Path $PSScriptRoot 'Test-ScoutHookSafety.ps1') -PluginDll $pluginDll -CecilDll (Join-Path $GTFO_DIR 'BepInEx\core\Mono.Cecil.dll')
    $pluginReferences = @([Reflection.Assembly]::LoadFrom($pluginDll).GetReferencedAssemblies() | ForEach-Object { $_.Name })
    # The public DLL must never carry an ExtraWeaponCustomization reference: it has to run on a profile
    # that does not have EWC at all. The projectile bridge is always compiled in instead, and binds EWC's
    # public events by reflection at runtime - so dropping the reference must not drop the capability.
    if ($pluginReferences -contains 'ExtraWeaponCustomization') { throw 'The public plugin must not reference ExtraWeaponCustomization.' }
    $coreModule = [Mono.Cecil.ModuleDefinition]::ReadModule($HawCoreDll)
    $bridgeType = @($coreModule.Types | Where-Object { $_.FullName -eq 'HawChow.GTFOCombatPanel.EwcProjectileBridge' })
    if ($bridgeType.Count -ne 1) { throw 'The dependency-free EWC projectile bridge must be compiled into every build (HawCore.dll).' }
    Write-Host 'OPTIONAL_EWC_BRIDGE: PASS (no assembly reference; runtime event binding compiled in)'
    if ($DisableEwcBridge) { Write-Host 'EWC_API_CONTRACT: skipped by -DisableEwcBridge' }
    elseif (Test-Path -LiteralPath $selectedEwcDll -PathType Leaf) {
        & (Join-Path $PSScriptRoot 'Test-EwcApi.ps1') -EwcDll $selectedEwcDll -CecilDll (Join-Path $GTFO_DIR 'BepInEx\core\Mono.Cecil.dll')
        if ($LASTEXITCODE -ne 0) { throw "The EWC DLL beside this profile does not expose the members the bridge reads." }
    }
    else { Write-Host 'EWC_API_CONTRACT: skipped; this profile has no EWC DLL to check against.' }
    Write-Host 'Running combat statistics and formatting smoke tests...'
    & $DotnetExe run --project $testProject --configuration Release --verbosity minimal
    if ($LASTEXITCODE -ne 0) { throw "Smoke tests failed with exit code $LASTEXITCODE" }
    Write-Host 'Running production config file watcher tests...'
    & $DotnetExe run --project (Join-Path $projectRoot 'tests\GTFOCombatPanel.ConfigWatcher\GTFOCombatPanel.ConfigWatcher.csproj') --configuration Release --verbosity minimal "-p:GTFO_DIR=$GTFO_DIR"
    if ($LASTEXITCODE -ne 0) { throw "Config watcher tests failed with exit code $LASTEXITCODE" }
    Write-Host 'Running HawCore global settings wiring tests...'
    & $DotnetExe run --project (Join-Path $projectRoot 'tests\GTFOCombatPanel.GlobalSettings\GTFOCombatPanel.GlobalSettings.csproj') --configuration Release --verbosity minimal "-p:GTFO_DIR=$GTFO_DIR"
    if ($LASTEXITCODE -ne 0) { throw "Global settings tests failed with exit code $LASTEXITCODE" }
    # The supply suite reads the DLL this run just built: `HAWCORE_DLL` is the shared collecting/ledger build and
    # `PANEL_DLL` is the UI build. `DisinfectionWiringScenarios` whitelists every call in the give's open/close,
    # the two installed slots and the healer's guard, which is the positive constraint the source-shape gates below
    # cannot make.
    Write-Host "Running supply giver attribution tests against $pluginDll and $HawCoreDll..."
    $env:PANEL_DLL = $pluginDll
    $env:HAWCORE_DLL = $HawCoreDll
    & $DotnetExe run --project (Join-Path $projectRoot 'tests\GTFOCombatPanel.Supply\GTFOCombatPanel.Supply.csproj') --configuration Release --verbosity minimal
    if ($LASTEXITCODE -ne 0) { throw "Supply attribution tests failed with exit code $LASTEXITCODE" }
    Write-Host 'Running native scan request/confirmation pipeline replay...'
    & $DotnetExe run --project (Join-Path $projectRoot 'tests\GTFOCombatPanel.Scan\GTFOCombatPanel.Scan.csproj') --configuration Release --verbosity minimal
    if ($LASTEXITCODE -ne 0) { throw "Scan pipeline tests failed with exit code $LASTEXITCODE" }

    $manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
    # The expected version is read from the plugin itself, so this check cannot go stale the next time the
    # version is bumped: the package and the DLL are compared against the one place the version is written.
    $pluginInfo = Get-Content -LiteralPath (Join-Path $projectRoot 'PluginInfo.cs') -Raw -Encoding UTF8
    $pluginVersion = [regex]::Match($pluginInfo, 'Version\s*=\s*"([^"]+)"').Groups[1].Value
    if ($manifest.name -ne 'CombatPanel' -or $manifest.version_number -ne $pluginVersion) {
        throw "Thunderstore package name/version mismatch: the manifest says '$($manifest.version_number)', the plugin says '$pluginVersion'."
    }
    $hawManifest = Join-Path $repoRoot 'core\HawCore\Thunderstore\manifest.json'
    if (-not (Test-Path -LiteralPath $hawManifest)) { throw 'A verified sibling core/HawCore/Thunderstore/manifest.json is required for dependency validation.' }
    $hawVersion = (Get-Content -Raw -Encoding UTF8 -LiteralPath $hawManifest | ConvertFrom-Json).version_number
    if ([version]$hawVersion -lt [version]'1.3.24') {
        throw "The sibling HawCore manifest says $hawVersion; CombatPanel 1.19.101 requires HawCore 1.3.24 or newer."
    }
    $hawDllVersion = [Reflection.AssemblyName]::GetAssemblyName($HawCoreDll).Version
    if ($hawDllVersion -ne [version]($hawVersion + '.0')) {
        throw "HawCoreDll '$HawCoreDll' is version $hawDllVersion but the sibling HawCore manifest is $hawVersion; build the current core or pass the matching -HawCoreDll."
    }
    if ($manifest.dependencies.Count -ne 2 -or $manifest.dependencies[0] -ne 'BepInEx-BepInExPack_GTFO-3.2.4' -or $manifest.dependencies[1] -ne 'HawChow-HawCore-1.3.25') {
        throw 'Package must depend only on the BepInEx GTFO pack and HawChow-HawCore-1.3.25.'
    }
    if (-not (Get-Content (Join-Path $projectRoot 'Plugin.cs') -Raw).Contains('[BepInDependency(HawCoreLink.HawCorePluginGuid, ">=1.3.24")]')) {
        throw 'Plugin.cs must declare BepInDependency on HawChow.HawCore >=1.3.24.'
    }
    if ($manifest.description.Length -gt 256) {
        throw "Thunderstore rejects a manifest description longer than 256 characters; this one is $($manifest.description.Length)."
    }
    # The HUD projects ONCE per refresh and sorts that same list. Since 1.19.79 the panel reads the frame-owned
    # rows (`DisplayRowsForHud`), so the check names that door and additionally refuses a second `DisplayRows()`
    # anywhere in the file - which would be a second full projection of the roster on every poll.
    $panelSource = Get-Content (Join-Path $projectRoot 'PanelBehaviour.cs') -Raw
    $hudProjection = $panelSource.Contains('List<CombatPlayer> squad = CombatSync.DisplayRowsForHud();') -and
        $panelSource.Contains('squad.OrderBy(p => p.DisplaySlot)') -and
        -not $panelSource.Contains('CombatSync.DisplayRows()')
    $resultProjection = (Get-Content (Join-Path $projectRoot 'ResultsDisplay.cs') -Raw).Contains('CombatTracker.SettlementView().OrderBy(')
    $handoff = (Get-Content (Join-Path $projectRoot 'CombatTracker.cs') -Raw).Contains('ResultRows.Update(CombatSync.DisplayRows(), CombatSync.Generation)')
    if (-not $hudProjection -or -not $resultProjection -or -not $handoff) {
        throw 'HUD and settlement handoff must consume the shared squad projection.'
    }
    Write-Host 'DISPLAY_PROJECTION_WIRING: PASS'
    $resultsSource = Get-Content (Join-Path $projectRoot 'ResultsDisplay.cs') -Raw
    $impactSource = Get-Content (Join-Path $projectRoot 'ImpactMetrics.cs') -Raw
    $hasToolSlot = $resultsSource.Contains('WeaponOf(player, InventorySlot.GearClass)')
    $passesToolName = $resultsSource.Contains('                tool);')
    $mapsToolName = $impactSource.Contains('ToolName = tool?.Name ?? string.Empty')
    if (-not $hasToolSlot -or -not $passesToolName -or -not $mapsToolName) {
        throw 'Settlement tool rows must carry the equipped GearClass identity into ImpactInput.'
    }
    Write-Host 'SETTLEMENT_TOOL_PROJECTION: PASS'
    # The real completion edge still protects the success page even though the board is bottom-aligned.
    $usesVisibleCompletion = $resultsSource.Contains('CompletionBounds.Deepest(') -and $resultsSource.Contains('Completion.Observe(Time.frameCount, true, area.Top)')
    $anchorsOnLowerEdge = $resultsSource.Contains('bottomAligned: true') -and -not $resultsSource.Contains('bottomAligned: false')
    # Failure logs the title used for readiness separately from the actual placement edge.
    $namesTheAnchor = $resultsSource.Contains('titleSource={titleSource}') -and $resultsSource.Contains('anchorSource=')
    # The failure page's own title is now gated by `ResultTitleGate` (full opacity over a still edge) and there is no
    # bounded give-up that ends in a placement: the strip is refused until the gate answers settled.
    $refusesUnsettledTitle = $resultsSource.Contains('anchorSettled = Title.Observe(Time.frameCount, active, alpha, measured') -and $resultsSource.Contains('if (!anchorSettled)')
    # A world-space renderer is measured from its own bounds, so the projection must go through `ScreenBounds` and
    # must not sit behind a RectTransform any more; and a success page whose completion section could not be measured
    # is deferred (`ResultsUpperBound.Decide`) instead of being placed at the historical fraction of the window,
    # which sits above the icons and captions. The smoke suite asserts both policies; these two lines assert that the
    # runtime actually calls them.
    $measuresRendererBounds = $resultsSource.Contains('ScreenBounds.TryFromCorners(') -and $resultsSource.Contains('renderer.bounds')
    $defersWithoutMeasuredSection = $resultsSource.Contains('ResultsUpperBound.Decide(') -and -not $resultsSource.Contains('ResultsRegion.Resolve(false')
    $upperBoundBroken = (-not $usesVisibleCompletion) -or (-not $anchorsOnLowerEdge) -or (-not $namesTheAnchor) -or (-not $refusesUnsettledTitle) -or (-not $measuresRendererBounds) -or (-not $defersWithoutMeasuredSection)
    if ($upperBoundBroken) {
        throw 'The result board must preserve the measured completion section, bottom-align inside the safe strip, defer if the completion edge is unreadable, identify its anchors, and keep the failure-page readiness gate.'
    }
    Write-Host 'RESULT_BOARD_UPPER_BOUND: PASS'
    # Neither settlement page may be measured before its own anchors are real, and no number of frames may turn a
    # missing anchor into a placement: the gates only answer for an edge that was really read twice, the title only for
    # full opacity over a still edge, and a page that never hands one over keeps the vanilla screen and is retried at the
    # bounded cadence. A page that moves after the board was placed is fitted again without an F8 toggle. The policies
    # themselves are asserted in tests/GTFOCombatPanel.Smoke/Release11912Scenarios.cs; these lines assert the runtime
    # calls them.
    $waitsForSettledTitle = $resultsSource.Contains('anchorSettled = Title.Observe(Time.frameCount, active, alpha, measured') -and $resultsSource.Contains('if (!anchorSettled)')
    $waitsForSettledFooter = $resultsSource.Contains('Footer.Observe(Time.frameCount, measured, top)')
    $waitsForSettledUpperBound = $resultsSource.Contains('Completion.Observe(Time.frameCount, true, area.Top)')
    $boundedRetry = $resultsSource.Contains('if (!Retry.Due(Time.frameCount)) return;')
    $noTimeoutReady = -not (Get-Content (Join-Path $projectRoot 'ResultsPagePolicy.cs') -Raw).Contains('|| _attempts >= SettleAttempts')
    $anchorLatchedAsGuess = $resultsSource.Contains('strip.ButtonMeasured && strip.AnchorMeasured && float.IsFinite(strip.ButtonHeight)')
    $remeasuresMovedPage = $resultsSource.Contains('Drift.Record(Time.frameCount, strip.Top, strip.Bottom - strip.Top);') -and $resultsSource.Contains('AnchorDriftDue(page, succeeded)')
    $settleBroken = (-not $waitsForSettledTitle) -or (-not $waitsForSettledFooter) -or (-not $waitsForSettledUpperBound) -or (-not $boundedRetry) -or (-not $noTimeoutReady) -or (-not $anchorLatchedAsGuess) -or (-not $remeasuresMovedPage)
    if ($settleBroken) {
        throw 'Both settlement pages must place only from a real settled anchor, sample each Unity frame once, retry missing anchors at a bounded cadence, and re-fit a moved page without an F8 toggle.'
    }
    Write-Host 'RESULT_PAGE_SETTLE: PASS'
    $policySource = Get-Content (Join-Path $projectRoot 'ResultsPagePolicy.cs') -Raw
    $failureAnchorPolicy = $policySource.Contains('public static class FailureTitleAnchorPolicy') -and $policySource.Contains('bool missionActive, bool missionTextPresent, bool missionGeometryMeasured, bool failureSequenceFinished)') -and $policySource.Contains('FailureTitleAnchorKind.MissionTitleLayoutAfterSequence') -and $resultsSource.Contains('FailureTitleAnchorPolicy.Select(client, nativeFooterVisible') -and $resultsSource.Contains('TextMeshPro heading = missionTitle;') -and $resultsSource.Contains('protectWaitingStatus ? guestStatus : null') -and $resultsSource.Contains('FailureSequenceStartedPatch') -and $resultsSource.Contains('FailureSequenceFinishedPatch') -and $resultsSource.Contains('failureSequenceFinished={sequenceFinished.ToString().ToLowerInvariant()}') -and $resultsSource.Contains('titleSource={titleSource}') -and $resultsSource.Contains('sameFrameInvalidations={Title.SameFrameInvalidations}') -and $resultsSource.Contains('geometryMeasured={measured.ToString().ToLowerInvariant()}') -and $resultsSource.Contains('rawTextAlpha={(float.IsFinite(rawTextAlpha)') -and $resultsSource.Contains('if (!float.IsFinite(text)) return float.NaN;') -and $resultsSource.Contains('if (!float.IsFinite(groupAlpha)) return float.NaN;') -and -not $resultsSource.Contains('FailureTitleAnchorKind.GuestWaitingStatus')
    if (-not $failureAnchorPolicy) { throw 'Failure title placement must use a full-opacity native title or a measured mission-title layout after native sequence completion; waiting status is lower protection only.' }
    Write-Host 'RESULT_FAILURE_TITLE_ANCHOR: PASS'
    $siblingParentCoverage = $resultsSource.Contains('Transform parent = source.transform.parent;') -and $resultsSource.Contains('parent.GetComponentsInChildren<CM_Item>(true)') -and $resultsSource.Contains('parentCoverageComplete')
    $nativeControlsMeasured = $resultsSource.Contains('menuPage.m_allItems') -and $resultsSource.Contains('GetComponentsInChildren<CM_Item>(true)') -and $siblingParentCoverage
    $noFooterNeedsProof = $policySource.Contains('public sealed class ResultNoFooterGate') -and $resultsSource.Contains('ResultNoFooterSafeArea.TryResolve') -and $resultsSource.Contains('controls.FooterTop')
    $pageNativeFlags = $resultsSource.Contains('success.m_lobbyButtonVisible') -and $resultsSource.Contains('nativeFooterVisible = fail.m_lobbyButtonVisible')
    $measuredSafeAreaSource = $resultsSource.Contains('ResultFooterSource.ClientNoFooterSafeArea') -and $resultsSource.Contains('if (!BoardStillSafe())') -and $resultsSource.Contains('ResultInteractionStripPolicy.OverlapsBoard(') -and $resultsSource.Contains('DeferBoardForInteraction();')
    if (-not $nativeControlsMeasured -or -not $noFooterNeedsProof -or -not $pageNativeFlags -or -not $measuredSafeAreaSource) {
        throw 'Guest safe-area placement requires page registrations/tree, local action-parent scans, page visibility flags, a bounded proof gate and per-draw collision rejection.'
    }
    Write-Host 'RESULT_CLIENT_NO_FOOTER_SAFE_AREA: PASS'
    # The tool cell is chosen from the recorded figures first (the name is only a hint), and a slot is read from
    # its most specific real row rather than from the first entry the dictionary happens to yield.
    $toolDetailFromData = (Get-Content (Join-Path $projectRoot 'ImpactBoard.cs') -Raw).Contains('ToolDetailOf(counters, name)')
    $slotRowPolicy = $resultsSource.Contains('WeaponRows.For(player.Weapons, (int)slot)')
    if (-not $toolDetailFromData -or -not $slotRowPolicy) {
        throw 'The tool cell and the tool slot row must both be decided by recorded figures and the most specific real row.'
    }
    Write-Host 'SETTLEMENT_TOOL_DATA_FIRST: PASS'
    # The parasite-damage crash mitigation is one exclusion and nothing else: `HealthLossTargets.Accepts` is the only
    # observation list, it leaves `ReceiveParasiteDamage` out and names no other method, and the host gate on the sentry
    # ledger is untouched. 1.19.33 adds exactly one prefix and 1.19.35 restricts what it may seed; neither moves the credit.
    # The prefix calls the one seed entry point, that entry point fills the watermark from the game's own pre-call health,
    # and the *only* place `HealthLost` grows is the postfix, behind the level gate. The seed list
    # (`HealthLossTargets.Seedable`) is the accepted calls that report a hit, which is why `ReceiveTentacleGrabStop` is
    # named there: it carries damage and is therefore seeded - it is not a second exclusion, and `Accepts` still observes it.
    $healthSource = Get-Content (Join-Path $projectRoot 'HealthLossPatches.cs') -Raw
    $targetsSource = Get-Content (Join-Path $projectRoot 'HealthLossLedger.cs') -Raw
    # Comments are stripped before any rule is read: both files document the names they exclude, and a rule read from a
    # comment is not a rule.
    $healthCode = (($healthSource -split "`n") | ForEach-Object { ($_ -split '//')[0] }) -join "`n"
    $targetsCode = (($targetsSource -split "`n") | ForEach-Object { ($_ -split '//')[0] }) -join "`n"
    $acceptsBody = ([regex]::Match($targetsCode, 'public static bool Accepts\(string name\)\s*\{(?<body>.*?)\n    \}', 'Singleline')).Groups['body'].Value
    $seedableBody = ([regex]::Match($targetsCode, 'public static bool Seedable\(string name\)\s*\{(?<body>.*?)\n    \}', 'Singleline')).Groups['body'].Value
    $seedBody = ([regex]::Match($healthCode, 'internal static void SeedBefore\(Dam_PlayerDamageBase instance\)\s*\{(?<body>.*?)\n    \}', 'Singleline')).Groups['body'].Value
    $usesTargetPolicy = $healthCode.Contains('DamageBaseMethods(HealthLossTargets.Accepts)') -and `
        $healthCode.Contains('HealthLossPatches.DamageBaseMethods(HealthLossTargets.Seedable)')
    $oneExclusion = $acceptsBody.Contains('if (name == ParasiteDamage) return false;') -and `
        ([regex]::Matches($acceptsBody, 'return false;')).Count -eq 2 -and `
        ([regex]::Matches($acceptsBody, 'Receive')).Count -eq 1 -and `
        $targetsCode.Contains('public const string ParasiteDamage = "ReceiveParasiteDamage";') -and `
        ([regex]::Matches($targetsCode, '"Receive[A-Za-z]+"')).Count -eq 2 -and `
        $seedableBody.Contains('if (!Accepts(name)) return false;') -and `
        $seedableBody.Contains('if (name.EndsWith("Damage", StringComparison.Ordinal)) return true;') -and `
        $seedableBody.Contains('return name == "ReceiveTentacleGrabStop";')
    # Both slices are taken from the stripped text as well: a prefix body read out of a commented-out call would make
    # `Contains` below true with no call in the code, which is exactly the regression this rule has to catch.
    $prefixBody = (($healthCode -split '\[HarmonyPrefix\]')[1] -split '\[HarmonyPostfix\]')[0]
    $oneSeedPrefix = ([regex]::Matches($healthSource, '\[HarmonyPrefix\]')).Count -eq 1 -and `
        ([regex]::Matches($healthSource, '\[HarmonyPostfix\]')).Count -eq 1 -and `
        $prefixBody.Contains('HealthLossPatches.SeedBefore(__instance)') -and `
        $seedBody.Contains('Ledger.Seed(instance.Pointer, lookup, instance.Health, instance.HealthMax);') -and `
        ([regex]::Matches($healthCode, 'Ledger\.Seed\(')).Count -eq 1 -and `
        ([regex]::Matches($healthCode, 'Ledger\.Observe\(')).Count -eq 1
    $seedCreditsNothing = $prefixBody.Length -gt 0 -and -not $prefixBody.Contains('HealthLost') -and -not $prefixBody.Contains('InLevel') -and `
        $seedBody.Length -gt 0 -and -not $seedBody.Contains('HealthLost') -and -not $seedBody.Contains('InLevel') -and `
        ([regex]::Matches($healthCode, 'HealthLost = Math\.Min')).Count -eq 1 -and `
        $healthCode.Contains('GameStateManager.CurrentStateName != eGameStateName.InLevel')
    $observed = $healthCode.IndexOf('Ledger.Observe(__instance.Pointer', [StringComparison]::Ordinal)
    $gate = $healthCode.IndexOf('GameStateManager.CurrentStateName != eGameStateName.InLevel', [StringComparison]::Ordinal)
    $credit = $healthCode.IndexOf('counters.HealthLost = Math.Min', [StringComparison]::Ordinal)
    $creditOnlyInTheGatedPostfix = $observed -ge 0 -and $gate -gt $observed -and $credit -gt $gate
    # The sentry host gate is read from the stripped text too, and the stripped text must hold it in exactly one place:
    # the file also prints `SNet.IsMaster` in two diagnostic strings, and a gate named in a comment is not a gate.
    $toolStatsSource = Get-Content (Join-Path $projectRoot 'ToolStatsTracker.cs') -Raw
    $toolStatsCode = (($toolStatsSource -split "`n") | ForEach-Object { ($_ -split '//')[0] }) -join "`n"
    $sentryHostGate = ([regex]::Matches($toolStatsCode, [regex]::Escape('!SNet.IsMaster'))).Count -eq 1
    if (-not $usesTargetPolicy -or -not $oneExclusion -or -not $oneSeedPrefix -or -not $seedCreditsNothing -or `
        -not $creditOnlyInTheGatedPostfix -or -not $sentryHostGate) {
        throw 'The blood-loss observation must exclude exactly ReceiveParasiteDamage (and name no other method), seed the watermark only from the calls that report a hit and only through the one SeedBefore entry point, credit nothing in the seed path, credit in the level-gated postfix alone, observe every accepted method through the one postfix, and leave the sentry host gate in place.'
    }
    Write-Host 'HEALTH_LOSS_TARGET_WIRING: PASS'
    # A hello that arrives before the roster holds its sender is kept and re-judged, never accepted early.
    $syncSource = Get-Content (Join-Path $projectRoot 'CombatSync.cs') -Raw
    $exchangeSource = Get-Content (Join-Path $projectRoot 'SquadExchange.cs') -Raw
    $defersHellos = $exchangeSource.Contains('DeferHello(') -and $exchangeSource.Contains('TryTakeDeferredHello(')
    $rejudgesAfterRoster = $syncSource.Contains('RetryDeferredHellos();') -and $syncSource.Contains('Exchange.SetRoster(')
    # A hello kept from one run must not be re-judged against the next run's roster: the explicit expedition reset is
    # wired from `CombatSync.ResetExpedition`, and the smoke suite asserts that it actually empties the list.
    $dropsHellosOnReset = $syncSource.Contains('Exchange.ResetForExpedition();')
    if (-not $defersHellos -or -not $rejudgesAfterRoster -or -not $dropsHellosOnReset) {
        throw 'A hello refused for an older roster must be re-judged against the refreshed roster instead of being dropped, and the kept hellos must be dropped on the expedition reset.'
    }
    Write-Host 'SQUAD_HELLO_ROSTER_RACE: PASS'
    # Static source gate for the rule 1.19.38 replaced: `SquadCapability.EvidenceOf` used to end in
    # `if (_broadcast) return SquadEvidence.Broadcast;`, so every unproven peer in the slot list was spoken to for the
    # whole session - an unmodded machine's GTFO-API wrote one `[Error ...] which isn't registered` line per packet
    # (10225 of them in one 13051-line log). The rule now is a bounded probe, and it must not drift back.
    # This is a static source check, not a runtime behaviour proof: it reads the file, it never runs the gate.
    $capabilitySource = Get-Content (Join-Path $projectRoot 'SquadCapability.cs') -Raw
    $noUnprovenPass = -not $capabilitySource.Contains('return SquadEvidence.Broadcast;') -and `
        -not $capabilitySource.Contains('Broadcast = 3')
    $keepsBoundedProbe = $capabilitySource.Contains('ProbesSent(peer) < ProbeBudget') -and `
        $capabilitySource.Contains('if (_allowlist.Contains(peer)) return SquadEvidence.Allowlisted;')
    if (-not $noUnprovenPass -or -not $keepsBoundedProbe) {
        throw 'Static source check: EvidenceOf must not contain an unproven-pass branch (no `return SquadEvidence.Broadcast;`, no `Broadcast = 3`), and must keep the bounded probe (`ProbesSent(peer) < ProbeBudget`) behind the allowlist. A peer that has not proved itself is probed a bounded number of times, never broadcast to.'
    }
    Write-Host 'SQUAD_PROBE_BUDGET_STATIC: PASS (static source check; not a runtime behaviour proof)'
    $fontSource = Get-Content (Join-Path $projectRoot 'HudTable.cs') -Raw -Encoding UTF8
    $hasTmpDefault = $fontSource.Contains('TMP_Settings.defaultFontAsset')
    $reusesTmpSourceFont = $fontSource.Contains('sourceFontFile')
    $checksDirectCjkGlyphs = $fontSource.Contains("HasCharacter('任', false, false)")
    if (-not $hasTmpDefault -or -not $reusesTmpSourceFont -or -not $checksDirectCjkGlyphs) {
        throw 'Shared table font must resolve from a GTFO TMP asset with direct CJK glyphs.'
    }
    foreach ($file in @('PanelBehaviour.cs', 'ResultsDisplay.cs')) {
        if (-not (Get-Content (Join-Path $projectRoot $file) -Raw).Contains('HudTable.Draw')) {
            throw "Both overlay surfaces must use the shared GTFO TMP font renderer: $file"
        }
    }
    Write-Host 'GTFO_TMP_FONT_WIRING: PASS'
    # 1.19.65: a client's own effective enemy damage is spent from ONE balance per enemy instance, and an estimate the
    # enemy's own confirmed reading cannot support is taken back off the board again. The rules are pure and asserted by
    # the smoke suite; these lines assert the runtime routes both estimate entry points through the balance, that the
    # correction acts on the same three places the credit went, that the two client-side damage entrances consume a
    # pending spawn first, that the host's authority is still refused at its one place, and that the balance is cleared
    # with the expedition and on an enemy's own spawn edge. Comments are stripped first, so a rule read out of a comment
    # is not a rule.
    $budgetSource = Get-Content (Join-Path $projectRoot 'OptionalDamageEvents.cs') -Raw
    $budgetCode = (($budgetSource -split "`n") | ForEach-Object { ($_ -split '//')[0] }) -join "`n"
    $trackerSource = Get-Content (Join-Path $projectRoot 'CombatTracker.cs') -Raw
    $trackerCode = (($trackerSource -split "`n") | ForEach-Object { ($_ -split '//')[0] }) -join "`n"
    $statsCode = (($((Get-Content (Join-Path $projectRoot 'CombatStats.cs') -Raw) -split "`n") | ForEach-Object { ($_ -split '//')[0] }) -join "`n")
    $impactCode = (($((Get-Content (Join-Path $projectRoot 'ImpactMetrics.cs') -Raw) -split "`n") | ForEach-Object { ($_ -split '//')[0] }) -join "`n")
    $oneBalancePerEnemy = $budgetCode.Contains('internal sealed class EnemyHealthBudget') -and `
        $budgetCode.Contains('taken = Math.Min(wanted, row.Remaining)') -and `
        $budgetCode.Contains('if (attributable) withdrawn = WithdrawUnsupported(row, healthBefore);') -and `
        $budgetCode.Contains('if (health < row.Remaining) row.Opened = health + row.Credited;') -and `
        $budgetCode.Contains('bool reused = row != null && owner != IntPtr.Zero && row.Owner != IntPtr.Zero && row.Owner != owner;')
    $correctionReachesEveryPlace = $budgetCode.Contains('estimate.Player?.Total.WithdrawEnemyDamage(take);') -and `
        $budgetCode.Contains('estimate.Weapon?.Counters.WithdrawEnemyDamage(take);') -and `
        $budgetCode.Contains('if (estimate.Scout) estimate.Player?.Impact.WithdrawScoutDamage(take);') -and `
        $budgetCode.Contains('if (!attributable && player != null)') -and `
        $statsCode.Contains('public void WithdrawEnemyDamage(double amount)') -and `
        $impactCode.Contains('public void WithdrawScoutDamage(double amount)')
    $localPathUsesTheBalance = $trackerCode.Contains('Budget.Charge(limb.m_base.Pointer, OwnerPointer(limb.m_base), player, weapon, scout,') -and `
        $trackerCode.Contains('LocalOutgoingRule.Amount(healthBefore, healthAfter, dam), measured,') -and `
        -not $trackerCode.Contains('float amount = (float)LocalOutgoingRule.Amount(')
    $ewcPathUsesTheBalance = $trackerCode.Contains('bool client = !SNet.IsMaster && !CombatSync.HostHasDamageForLocal;') -and `
        $trackerCode.Contains('amount = Budget.Charge(target.Pointer, OwnerPointer(target), sample.Player, sample.Weapon, scout,') -and `
        $trackerCode.Contains('sample.HealthBefore, healthAfter, residual, measured, out withdrawn);')
    $hostAuthorityKept = ([regex]::Matches($trackerCode, [regex]::Escape('if (SNet.IsMaster || CombatSync.HostHasDamageForLocal) return;'))).Count -eq 1 -and `
        ([regex]::Matches($trackerCode, [regex]::Escape('bool client = !SNet.IsMaster && !CombatSync.HostHasDamageForLocal;'))).Count -eq 1
    $pendingSpawnConsumedFirst = ([regex]::Matches($trackerCode, [regex]::Escape('ConsumePendingSpawn('))).Count -eq 3 -and `
        $trackerCode.Contains('private static void ConsumePendingSpawn(Dam_EnemyDamageBase damage)') -and `
        $trackerCode.Contains('!PendingEnemySpawns.Take(damage.Owner.Pointer)') -and `
        $trackerCode.Contains('ConsumePendingSpawn(limb.m_base);') -and `
        $trackerCode.Contains('if (client) ConsumePendingSpawn(target);')
    $balanceResetWiring = $trackerCode.Contains('EnemyCredits.Clear(); Budget.Clear();') -and `
        $trackerCode.Contains('Deaths.Spawn(pointer); EnemyCredits.Spawn(pointer); Budget.Spawn(pointer);')
    if (-not $oneBalancePerEnemy -or -not $correctionReachesEveryPlace -or -not $localPathUsesTheBalance -or `
        -not $ewcPathUsesTheBalance -or -not $hostAuthorityKept -or -not $pendingSpawnConsumedFirst -or -not $balanceResetWiring) {
        throw 'The client''s own damage estimate must be spent from one balance per enemy instance (`EnemyHealthBudget`), an attributable reading must be able to take back only the estimates it cannot support - on the player''s total, the weapon row and the Scout row alike, never a confirmed credit, and never on an unattributed reading - both estimate entry points must route through it behind the host refusal at its one place, the two client-side entrances must consume a pending spawn before touching anything keyed by a pointer, and the balance must be cleared with the expedition and on an enemy''s own spawn edge.'
    }
    Write-Host 'LOCAL_DAMAGE_BALANCE_WIRING: PASS (static source check; the rules themselves are asserted by the smoke suite)'
    # 1.19.74: a *counted* zero is no longer printed as `?`. The recorded Survival run of 2026-12-03 16:58 (host, three
    # bots, no client) settled at `88.9% / 1 / 0 / ?` and `25.0% / 2 / 0 / ?` although that machine had opened every pack
    # of the run in its own bracket and counted those rows none: `SelfMedicalKnown` was only set by the credit itself.
    # The answer is the run's coverage now, and it is asked on the frame. The review of that candidate found the answer
    # could still be claimed where it was not known, so these lines also assert the fixes: the run is anchored on the
    # level's own `Generating` edge (never on the first in-level frame of a machine that walked in), the roster is a
    # three-valued fact merged monotonically (never "no remote seat was seen once"), an application whose native call
    # threw and a give the hook could not read are counted instead of dropped, and the refusal is one line per change of
    # answer plus one line when the run settles. The rule itself and its refusals are asserted by the supply suite.
    $runtimePath = Join-Path $repoRoot 'core\HawCore\Modules\CombatSharing\CombatSharingRuntime.cs'
    if (-not (Test-Path -LiteralPath $runtimePath -PathType Leaf)) { throw "Required shared combat runtime source is missing: $runtimePath" }
    $runtimeSource = Get-Content -LiteralPath $runtimePath -Raw
    $runtimeCode = (($runtimeSource -split "`n") | ForEach-Object { ($_ -split '//')[0] }) -join "`n"
    $panelSource = Get-Content (Join-Path $projectRoot 'PanelBehaviour.cs') -Raw
    $panelCode = (($panelSource -split "`n") | ForEach-Object { ($_ -split '//')[0] }) -join "`n"
    $coverageCode = (((Get-Content (Join-Path $projectRoot 'MedicalCoverage.cs') -Raw) -split "`n") | ForEach-Object { ($_ -split '//')[0] }) -join "`n"
    $supplyCode = (((Get-Content (Join-Path $projectRoot 'SupplyTracker.cs') -Raw) -split "`n") | ForEach-Object { ($_ -split '//')[0] }) -join "`n"
    $packCode = (((Get-Content (Join-Path $projectRoot 'PackApplication.cs') -Raw) -split "`n") | ForEach-Object { ($_ -split '//')[0] }) -join "`n"
    $refreshAt = $runtimeCode.IndexOf('SupplyTracker.RefreshMedicalCoverage();', [StringComparison]::Ordinal)
    $snapshotAt = $runtimeCode.IndexOf('CombatTracker.ObserveState(state);', [StringComparison]::Ordinal)
    $refreshesOnce = $refreshAt -ge 0 -and $refreshAt -eq $runtimeCode.LastIndexOf('SupplyTracker.RefreshMedicalCoverage();', [StringComparison]::Ordinal)
    $refreshBeforeSnapshot = $refreshAt -ge 0 -and $snapshotAt -gt $refreshAt
    $ruleNeedsTheRun = $coverageCode.Contains('facts.Authority && facts.WholeRun && facts.Roster == MedicalRosterEvidence.AllSeatsAccounted') -and `
        $coverageCode.Contains('&& facts.HumanApplication && facts.BotApplication && facts.HealthGive') -and `
        $coverageCode.Contains('&& facts.UnownedApplications == 0 && facts.InterruptedApplications == 0') -and `
        $coverageCode.Contains('&& facts.ReassignedGives == 0 && facts.UnobservedGives == 0') -and `
        $coverageCode.Contains('&& facts.SkippedReceivers == 0;')
    $unclaimedIsDiagnostic = -not $coverageCode.Contains('facts.UnclaimedGives == 0')
    $noBotShortcut = -not $coverageCode.Contains('IsBot') -and -not $supplyCode.Contains('IsBot) return true')
    $factsAreObserved = $supplyCode.Contains('Packs.UnownedBrackets,') -and `
        $supplyCode.Contains('Packs.InterruptedBrackets,') -and `
        $supplyCode.Contains('Packs.MismatchedGives,') -and `
        $supplyCode.Contains('Packs.UnobservedGives,') -and `
        $supplyCode.Contains('Credit.Skipped,') -and `
        $supplyCode.Contains('Packs.UnbracketedGives);') -and `
        $supplyCode.Contains('PackApplicationPatches.HumanApplyInstalled,') -and `
        $supplyCode.Contains('PackApplicationPatches.BotApplyInstalled,') -and `
        $supplyCode.Contains('PackApplicationPatches.HealthGiveInstalled,')
    $refreshAsksTheRule = $supplyCode.Contains('bool covered = MedicalCoverage.Complete(facts);') -and `
        $supplyCode.Contains('player?.Impact?.SetMedicalCoverage(covered);')
    function Get-Braced([string]$text, [int]$from) {
        $open = $text.IndexOf('{', $from)
        if ($open -lt 0) { return '' }
        $depth = 0; $quote = [char]0
        for ($i = $open; $i -lt $text.Length; $i++) {
            $c = $text[$i]
            if ($quote -ne [char]0) {
                if ($c -eq '\') { $i++; continue }
                if ($c -eq $quote) { $quote = [char]0 }
                continue
            }
            if ($c -eq '"' -or $c -eq "'") { $quote = $c; continue }
            if ($c -eq '{') { $depth++ }
            elseif ($c -eq '}') { $depth--; if ($depth -eq 0) { return $text.Substring($open + 1, $i - $open - 1) } }
        }
        return ''
    }
    function Get-CodeMethodBody([string]$code, [string]$signature) {
        $at = $code.IndexOf($signature, [StringComparison]::Ordinal)
        if ($at -lt 0) { return '' }
        return Get-Braced $code ($at + $signature.Length)
    }
    function Get-TightCode([string]$text) { return (($text -replace '\s+', ' ').Trim()) }
    function Get-CodeIfBlock([string]$text, [string]$condition) {
        $tight = Get-TightCode $text
        $head = 'if (' + (Get-TightCode $condition) + ')'
        $at = $tight.IndexOf($head, [StringComparison]::Ordinal)
        if ($at -lt 0) { return '' }
        $i = $at + $head.Length
        while ($i -lt $tight.Length -and [char]::IsWhiteSpace($tight[$i])) { $i++ }
        if ($i -ge $tight.Length -or $tight[$i] -ne '{') { return '' }
        return Get-Braced $tight $i
    }
    function Count-Code([string]$text, [string]$needle) { return ([regex]::Matches($text, [regex]::Escape($needle))).Count }
    $beginBody = Get-TightCode (Get-CodeMethodBody $supplyCode 'internal static void BeginMedicalRun(bool isMaster, bool fromGenerating)')
    $resetBody = Get-TightCode (Get-CodeMethodBody $trackerCode 'private static void ClearMeasurements(eGameStateName state)')
    $anchorBeginBody = Get-TightCode (Get-CodeMethodBody $coverageCode 'public void Begin(bool isMaster, bool fromGenerating)')
    $runIsAnchored = (Count-Code $beginBody 'Anchor.Begin(isMaster, fromGenerating);') -eq 1 -and `
        (Count-Code $resetBody 'SupplyTracker.BeginMedicalRun(SNet.IsMaster, state == eGameStateName.Generating);') -eq 1 -and `
        (Count-Code $anchorBeginBody '_begun = true;') -eq 1 -and `
        $anchorBeginBody.Contains('_fromGenerating = fromGenerating;') -and `
        $anchorBeginBody.Contains('_masterAtStart = isMaster;')
    $rosterIsThreeValued = $coverageCode.Contains('public void NoteRosterRead(int namedSeats, bool remoteSeat, bool unknownSeat)') -and `
        $supplyCode.Contains('Anchor.NoteRosterRead(named, remote, unknown);') -and `
        $supplyCode.Contains('if (owner.Lookup == 0UL) { unknown = true; continue; }') -and `
        $supplyCode.Contains('Anchor.NoteRosterGap();')
    $lostApplicationAndGiveAreCounted = $packCode.Contains('if (error != null) { tally.InterruptedBrackets++; result.Outcome = PackApplyOutcome.Invalid; return result; }') -and `
        $packCode.Contains('public void NoteUnobservedGive() { _unobservedGives++; }') -and `
        $supplyCode.Contains('Packs.NoteUnobservedGive();')
    $factsBody = Get-TightCode (Get-CodeMethodBody $supplyCode 'internal static MedicalCoverageFacts CoverageFacts()')
    $freezeBlock = Get-CodeIfBlock $factsBody '!Anchor.Frozen && IsSettlementState()'
    $frozenAt = $factsBody.IndexOf('if (Anchor.Frozen) return Anchor.Settled;', [StringComparison]::Ordinal)
    $freezeAt = $factsBody.IndexOf('Anchor.Freeze(facts);', [StringComparison]::Ordinal)
    $runSettlesOnce = (Count-Code $factsBody 'if (Anchor.Frozen) return Anchor.Settled;') -eq 1 -and `
        (Count-Code $factsBody 'Anchor.Freeze(facts);') -eq 1 -and `
        (Count-Code $freezeBlock 'Anchor.Freeze(facts);') -eq 1 -and `
        $frozenAt -ge 0 -and $freezeAt -gt $frozenAt
    $noteBody = Get-TightCode (Get-CodeMethodBody $supplyCode 'private static void NoteCoverageChange(MedicalCoverageFacts facts, bool covered)')
    $changeCondition = '!_coverageLoggedAny || covered != _coverageLoggedCovered || !string.Equals(reason, _coverageLoggedReason, StringComparison.Ordinal)'
    $changeBlock = Get-CodeIfBlock $noteBody $changeCondition
    $finalBlock = Get-CodeIfBlock $noteBody 'Anchor.Frozen && !_coverageFinalLogged'
    $loggedAt = $changeBlock.IndexOf('_coverageLoggedAny = true;', [StringComparison]::Ordinal)
    $refusedAt = $changeBlock.IndexOf('Note("medical-coverage-refused-" + reason,', [StringComparison]::Ordinal)
    $finalLoggedAt = $finalBlock.IndexOf('_coverageFinalLogged = true;', [StringComparison]::Ordinal)
    $finalNoteAt = $finalBlock.IndexOf('Note("medical-coverage-final",', [StringComparison]::Ordinal)
    $diagnosticIsOneLinePerAnswer = (Count-Code $noteBody ('if (' + $changeCondition + ')')) -eq 1 -and `
        (Count-Code $changeBlock '_coverageLoggedAny = true;') -eq 1 -and `
        (Count-Code $changeBlock 'Note("medical-coverage-refused-" + reason,') -eq 1 -and `
        (Count-Code $noteBody 'Note("medical-coverage-refused-" + reason,') -eq 1 -and `
        (Count-Code $finalBlock '_coverageFinalLogged = true;') -eq 1 -and `
        (Count-Code $finalBlock 'Note("medical-coverage-final",') -eq 1 -and `
        (Count-Code $noteBody 'Note("medical-coverage-final",') -eq 1 -and `
        $loggedAt -ge 0 -and $refusedAt -gt $loggedAt -and $finalLoggedAt -ge 0 -and $finalNoteAt -gt $finalLoggedAt
    $latchesPerRun = $supplyCode.Contains('Anchor.Clear();') -and $supplyCode.Contains('ResetCoverage(); }')
    $answerIsWithdrawable = $impactCode.Contains('public void SetMedicalCoverage(bool covered) { SelfMedicalComplete = covered; SelfMedicalKnown = SelfMedicalCredited || covered; }')
    if (-not $refreshesOnce -or -not $refreshBeforeSnapshot -or -not $ruleNeedsTheRun -or -not $unclaimedIsDiagnostic -or `
        -not $noBotShortcut -or -not $factsAreObserved -or -not $refreshAsksTheRule -or -not $runIsAnchored -or `
        -not $rosterIsThreeValued -or -not $lostApplicationAndGiveAreCounted -or -not $runSettlesOnce -or `
        -not $diagnosticIsOneLinePerAnswer -or -not $latchesPerRun -or -not $answerIsWithdrawable) {
        throw 'The medical figure may only be printed as a counted zero when the run really is covered: the frame must refresh it once, before the settlement snapshot, from the lost-fact counters the ledgers observed and the three entry points; the run must be anchored on its own `Generating` edge, never on the first in-level frame of a machine that walked in; the roster must be a three-valued fact merged monotonically, not "no remote seat was seen once"; an application whose native call threw and a give the hook could not read must be counted rather than dropped; the settled run must keep the facts it settled with; and the refusal must be one line per change of answer, keyed on the reason, plus one line when the run settles - with no bot shortcut anywhere.'
    }
    Write-Host 'MEDICAL_COVERAGE_ZERO: PASS (static source check; the rule, its refusals and the cell are asserted by the supply suite)'
    # 1.19.76: a supply use is measured in the unit its own plan is written in - and a disinfection pack is not a
    # supply use at all, so it enters no supply efficiency. The recorded 1.19.74 Survival run (2026-12-03 17:45:54)
    # printed `effective=5, intended=20, mean=25.0%` beside `intendedRel=0.2` for a squad whose player data says
    # `"health": 25.0`, because the heal packet's *relative* share (`SNetwork.SFloat16`) was decoded against the
    # native 100-unit slot cap instead of the receiver's own maximum; 1.19.75 fixed that and then still wrote a
    # sample for every `GiveDisinfection` into the same average, which 1.19.76 deletes.
    #
    # `SUPPLY_PLAN_UNITS` keeps the runtime half of the units fix:
    #   * the heal is decoded with `pkt.health.Get(receiver.HealthMax)`, the same call the native `ReceiveAddHealth`
    #     makes before it clamps with `min(health + delta, HealthMax)`, and only on the host - whose write it is -
    #     may a sample be taken from it (a client's before/after pair is 0 because nothing happened there).
    # The arithmetic itself, the refusals and their red/green are asserted by the supply suite.
    $supplyHooks = (((Get-Content (Join-Path $projectRoot 'SupplyPatches.cs') -Raw) -split "`n") | ForEach-Object { ($_ -split '//')[0] }) -join "`n"
    $packHooks = (((Get-Content (Join-Path $projectRoot 'PackApplicationPatches.cs') -Raw) -split "`n") | ForEach-Object { ($_ -split '//')[0] }) -join "`n"
    $efficiencyCode = (((Get-Content (Join-Path $projectRoot 'SupplyEfficiency.cs') -Raw) -split "`n") | ForEach-Object { ($_ -split '//')[0] }) -join "`n"
    $planUnits = $supplyCode.Contains('double intended = SupplyEfficiency.HealPlan(data.health.Get(receiver.HealthMax));') -and `
        -not $supplyCode.Contains('data.health.Get(1f)') -and `
        -not $supplyCode.Contains('data.health.Get(100f)') -and `
        $supplyCode.Contains('if (!SupplyEfficiency.HealMeasurable(SNet.IsMaster, intended, before))') -and `
        $supplyCode.Contains('"health-not-authoritative"')
    if (-not $planUnits) {
        throw 'A supply use must be measured in the unit its plan is written in: the heal must be decoded with the receiver''s own HealthMax and only on the host whose write it is - never the native 100-unit cap, and never a fabricated 0 on a machine that changed nothing.'
    }
    Write-Host 'SUPPLY_PLAN_UNITS: PASS (static source check; the arithmetic, its red/green and the ledgers are asserted by the supply suite)'
    # 1.19.76: a disinfection pack enters no supply efficiency average. `PlayerAgent.GiveDisinfection` (RVA 0x1304950)
    # builds `pInfection { amount = -amountRel, mode = Add, effect = DisinfectionPack }` and applies it with
    # `Dam_PlayerDamageBase.ModifyInfection(data, true, true)` (RVA 0x1616490) in the same call; its body contains no
    # `AddHealth` and no health packet, so the give hands out no ammo, no tool and no health. 1.19.75 measured it
    # anyway (the give's `amountRel` as the plan, the receiver's `Damage.Infection` drop as the delivery,
    # `Record(scope.Giver, use, "disinfection")`), which put a ratio of an infection removal into the same per-use
    # average as the packs that really carry supply, on the giver's row even for a self-use, with a 0% for a give
    # that removed nothing.
    #
    # This gate is STATIC SOURCE SHAPE, like the one above it: it keeps the deleted sample from being written back in
    # the files this run reads. The POSITIVE constraint - what the built methods really call - is
    # `tests\GTFOCombatPanel.Supply\DisinfectionWiringScenarios.cs`, which reads the DLL this run just built
    # (`PANEL_DLL`) with Mono.Cecil and whitelists every call in the give's open/close, the two installed slots and the
    # healer's guard. The rule-level cases (one published scope per give, the shipped per-call average, the pack
    # ledger, the heal after the give) are driven as behaviour in the same supply suite and labelled as rule replay.
    $noDisinfectionSample = -not $supplyCode.Contains('DisinfectionApplication') -and `
        -not $supplyCode.Contains('Record(scope.Giver, use, "disinfection")') -and `
        -not $supplyCode.Contains('use.AddChange(0.0') -and `
        -not $supplyCode.Contains('.Infection') -and `
        -not $supplyCode.Contains('DisinfectionPlan') -and `
        -not $supplyCode.Contains('SupplyEfficiency.Removed')
    $ruleHasNoDisinfectionSample = (-not $efficiencyCode.Contains('DisinfectionPlan')) -and `
        (-not $efficiencyCode.Contains('DisinfectionApplication')) -and `
        (-not $efficiencyCode.Contains('public static double Removed(double before, double after)')) -and `
        $efficiencyCode.Contains('public static double HealPlan(double decodedDelta)') -and `
        $efficiencyCode.Contains('public static bool HealMeasurable(bool authoritative, double plan, double before)')
    $guardIsKept = $supplyCode.Contains('if (IsDisinfectionGive(receiverOwner)) return new HealthChange { Disinfection = true };') -and `
        $supplyCode.Contains('if (change.Disinfection)') -and `
        $supplyCode.Contains('Packs.NoteExcludedGive(receiverOwner.Lookup, amountRel);') -and `
        $supplyCode.Contains('return bracket != null && bracket.Inside(receiver.Lookup);')
    $scopeIsKept = $supplyCode.Contains('internal static DisinfectionScope BeginDisinfection(PlayerAgent receiver)') -and `
        $supplyCode.Contains('internal static void EndDisinfection(DisinfectionScope scope)') -and `
        $supplyCode.Contains('if (bracket != null) bracket.Release(scope.Slot);') -and `
        $packHooks.Contains('nameof(PlayerAgent.GiveDisinfection)') -and `
        $packHooks.Contains('__state = SupplyTracker.BeginDisinfection(__instance);') -and `
        $packHooks.Contains('SupplyTracker.EndDisinfection(__state);') -and `
        -not $supplyHooks.Contains('nameof(PlayerAgent.GiveDisinfection)') -and `
        -not $supplyHooks.Contains('nameof(Dam_PlayerDamageBase.ReceiveModifyInfection)')
    # A disinfection give that did not finish may not leave a scope standing on this thread either: the receiver is
    # read (and can throw) BEFORE the frame is published, and the finalizer pops exactly this give's own frame.
    $bracketCode = (((Get-Content (Join-Path $projectRoot 'DisinfectionBracket.cs') -Raw) -split "`n") | ForEach-Object { ($_ -split '//')[0] }) -join "`n"
    $readAt = $supplyCode.IndexOf('scope.Receiver = receiver.Owner;', [StringComparison]::Ordinal)
    $enterAt = $supplyCode.IndexOf('scope.Slot = Brackets.Enter(', [StringComparison]::Ordinal)
    $readBeforePublish = $readAt -ge 0 -and $enterAt -gt $readAt
    $noEarlyPublish = -not $supplyCode.Contains('_disinfection = scope;') -and -not $supplyCode.Contains('DisinfectionScope Previous')
    $beginIsTakenBack = $supplyCode.Contains('Brackets.Release(scope != null ? scope.Slot : null);')
    $bracketPublishesAfterTheRead = $bracketCode.Contains('if (read != null) read();') -and `
        $bracketCode.IndexOf('Publish(frame);', [StringComparison]::Ordinal) -gt $bracketCode.IndexOf('if (read != null) read();', [StringComparison]::Ordinal) -and `
        $bracketCode.Contains('Release(frame);') -and $bracketCode.Contains('throw;')
    $bracketPopsOnlyTheTop = $bracketCode.Contains('if (!ReferenceEquals(_top, frame)) return false;')
    if (-not $noDisinfectionSample -or -not $ruleHasNoDisinfectionSample -or -not $guardIsKept -or -not $scopeIsKept -or `
        -not $readBeforePublish -or -not $noEarlyPublish -or -not $beginIsTakenBack -or `
        -not $bracketPublishesAfterTheRead -or -not $bracketPopsOnlyTheTop) {
        throw 'A disinfection pack is not a supply use and must enter no supply efficiency: no plan/delivery rule, no infection read, no `Record(scope.Giver, use, "disinfection")`, no zero-before/removed-after change and no `disinfection` supply kind anywhere in the tracker or the rule file - while the give''s own scope stays (published only after the receiver it answers for was read, popped exactly by its finalizer, with the nesting and a begin that threw both leaving nothing standing), the guard stays on both halves of the heal, a heal inside a give is still only an excluded ledger number, and the named-slot installer remains its only binding.'
    }
    Write-Host 'SUPPLY_DISINFECTION_OUT_OF_EFFICIENCY: PASS (static source check; the behaviour - no sample for a give alone, the packs'' count and mean unchanged beside it, no pack claimed from it, the next heal measured again - is asserted by the supply suite)'

    # 1.19.99: the panel compiles against HawCore's shared stats types (HawCore >=1.3.17) while
    # host kill attribution still reaches the Consumer through reflection; keep one AwardKill
    # entry, compile-time core wiring, the reflected bridge, and certain attribution only.
    $bridgeSource = Get-Content (Join-Path $projectRoot 'HostKillSync.cs') -Raw
    $trackerSource = Get-Content (Join-Path $projectRoot 'CombatTracker.cs') -Raw
    $coreSource = Get-Content (Join-Path $projectRoot 'HawCoreLink.cs') -Raw
    $pluginGateSource = Get-Content (Join-Path $projectRoot 'Plugin.cs') -Raw
    $awardDeclarations = ([regex]::Matches($trackerSource, 'private static void AwardKill\(')).Count
    # 1.19.101: the panel hard-depends on HawCore >=1.3.24 (medical-zero display projection); keep the current floor below.
    $compileTimeCoreWiring = $pluginGateSource.Contains('[BepInDependency(HawCoreLink.HawCorePluginGuid, ">=1.3.24")]') -and
        $pluginGateSource.Contains('global::HawCore.CombatSharingHooks.SetSupportToolResolver') -and
        $trackerSource.Contains('global::HawCore.CombatContributions.Publish')
    $hostKillWiring = $trackerSource.Contains('if (!unified && HostKills.UnifiedHostActive) return;') -and `
        $trackerSource.Contains('HostKills.Refresh();') -and $coreSource.Contains('DiscoverConsumer') -and `
        $bridgeSource.Contains('HostKillCaptureActive') -and $bridgeSource.Contains('HintHostKill') -and `
        $bridgeSource.Contains('SubscribeHostKills') -and $bridgeSource.Contains('if (globalId == 0)')
    $mineOwnerOnly = $trackerSource.Contains('if (mineBlast && mineOwner != 0UL)') -and `
        -not $trackerSource.Contains('HostKills.Hint(enemy, attackerLookup')
    $pluginRefs = $pluginReferences
    if ($awardDeclarations -ne 1 -or -not $compileTimeCoreWiring -or -not $hostKillWiring -or -not $mineOwnerOnly -or `
        -not ($pluginRefs -contains 'HawCore')) {
        throw 'Host kill unification must keep one AwardKill entry, compile against HawCore >=1.3.24 for the shared stats types and reflected Consumer bridge, honour zero global ids on the local sink, and hint only certain mine ownership.'
    }
    Write-Host 'HOST_KILL_UNIFIED_SINK: PASS (static source + assembly reference check; the behaviour is asserted by the smoke suite)'
    Write-Host 'VERIFY: PASS'
}
finally {
    Pop-Location
}
