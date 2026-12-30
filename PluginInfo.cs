[assembly: System.Reflection.AssemblyVersion(HawChow.GTFOCombatPanel.PluginInfo.Version + ".0")]
[assembly: System.Reflection.AssemblyFileVersion(HawChow.GTFOCombatPanel.PluginInfo.Version + ".0")]

namespace HawChow.GTFOCombatPanel;

internal static class PluginInfo
{
    internal const string Guid = "HawChow.GTFOCombatPanel";
    internal const string Name = "GTFOCombatPanel";
    // 1.19.49 (2026-11-23): the local carrier was 1.19.40 while the sources already carried the 1.19.41-1.19.48 work, so the
    // version could not tell two builds apart. This number is the one source of the assembly version, the file version, the
    // loader line, the settlement save's own "version" field and the Thunderstore manifest, and every fix delivery bumps the
    // patch digit before it is built - never the old number with different code behind it.
    // 1.19.50 (2026-11-23, review of the 1.19.49 build): the round-owned obstacle list, the reported margin and the absence
    // bound. 1.19.49 is a review build that was never packaged or published; this number is the one source of the assembly
    // version, the file version, the loader line, the settlement save's own "version" field and the Thunderstore manifest, and
    // every fix delivery bumps the patch digit before it is built - never an old number with different code behind it.
    // 1.19.51 (2026-11-23, the recorded 1080p success page): the success band's lower wall is the interaction that reaches the
    // board's own column, so a control standing beside the board no longer ends the band (the recorded page read 249..439 =
    // 190 px while the page offered 249..966 = 717 px, and showed eight of its thirty rows). The placed board's line now
    // states the rows the plate really holds and the plate's own height.
    // 1.19.52 (2026-11-23, review of the 1.19.51 build): F1 the success strip hangs from the *drawn* completion floor as well
    // as the laid-out edge (the recorded page read own=198 while the part drew to 333, so the board's top covered the
    // captions), and a standing board is deferred if the section draws past its band; F2/F6 the board's own column is
    // measured by the fit (two-phase, bounded) and used by the strict, the fail-open and the re-measured band alike,
    // never the page's footer control; F4 a refreshed grid with a new width is re-centred before it is committed; F5 the
    // success page may put the board in the free band below its actions when the strip above cannot show the whole table.
    // 1.19.53 (2026-11-23, the last open item of the 1.19.51 review): F1 the *band* now hangs from the same combined
    // anchor the on-screen check protects (`ResultSuccessBandAnchor.Resolve`: max(measured icon row, drawn floor)) - 1.19.52
    // raised `completion` to 333 but still resolved the band from `IconRowBottom()` = 233, so the region line said 349
    // while the board was placed from 249 and then refused for ever by the very check that knows the floor; the check also
    // judges the real plate (`board.Y`, header included) now, not the band's top. F6 the column uses the measured width
    // with `TryPlace`'s own centring (no implicit `min(width, screen - 48)`). The fit reserves the header in its box, so a
    // short band shows every row at the largest glyph that really fits (the recorded 426 px lower band: 8 px, 30/30)
    // instead of answering a glyph the placement then refuses.
    // 1.19.56 (2026-11-24, independent review of the 1.19.55 build): the pointer conversion is the 1.19.54 flip again - `Camera.WorldToScreenPoint` already answers in window pixels, so 1.19.55 converted a point that needed none (C); the scan and the hide now ask one classifier (`ResultVanillaClassify`), so a decoration inside the page own artifact/report blocks is neither a wall nor impossible to hide; the failure band applies the live title gap exactly once; `ResetPlacement` captures the page and the scroll owner before it clears them; an early board no longer short-circuits the poll and a success page with no provable footer gets a board at all (D).
    // 1.19.55 (2026-11-24, the recorded 2026-11-23 four-run session at 2560x1440 / 1280x960 / 1920x1080 / 1920x1080):
    // D the success board enters early and non-interactively the moment the page is live and this machine holds its own rows
    //   (`ResultEarlyBoardPolicy`), so no page needs F8 to show a table; the two loops behind "it only appears after F8" are
    //   fixed at the root - `Refresh` asked `_holdPage` (written only by a successful placement) whether this was a new page, so
    //   every refused repaint ran `ForgetPage` (895 `released` / 2,873 `completion parts` lines, `strictRefusals=1 of 60`), and
    //   `ResetPlacement` wiped `_widthProbe` every frame so the two-phase column could never finish. A host failure band's top
    //   is the live mission-failed title's own bottom again, so the table can never stand over it.
    // A the vanilla blocks are put away branch by branch when a presentational block carries an unregistered, switched-off
    //   `CM_Item`: the player's setting is honoured, the live action is untouched, and the page root is still never touched.
    // B the toggle is committed with a real clearance and a conflict is an overlap deeper than the page's own breathing, so a
    //   2 px hover drift no longer pauses and releases the button 32/30 times a session.
    // C the pointer, every measured rectangle and the drawn board go through one camera-raster -> window-pixel conversion
    //   (`ResultPointerSpace`), and one bounded `settlement space` line per page/window puts the GUI mouse position, the page
    //   pointer, the physical mouse and the committed rectangle side by side for the 4:3 page.
    // E the release line is once per page and the per-page budgets survive a repaint.
    // 1.19.57 (2026-11-24, independent review of the 1.19.56 build, five point fixes): the classifier's block identity is
    // aligned onto the node both sides belong to (`SameNode`: transform, then GameObject) instead of comparing a component's
    // pointer with an ancestor transform's - the comparison that could never be true, so no node was ever "inside" a
    // decoration block; the page is handed in and the three switches decide which block is a decoration at all
    // (`ResultVanillaBlockPolicy`), so a block the player asked to keep keeps the 1.19.54 fail-safe. `Registered` outranks
    // `ContainerRoot`/`VisualOnly`, `Unknown` is never `WholeBlock`, an unreadable registry is "registered" rather than
    // "free to hide", and only a branch that is provably inside the page's own block, carries no action and really renders
    // is moved - so a mixed block gives up its own visuals without ever taking a control with it. A standing early board is
    // kept across the retries of its own page (`ResultEarlyBoardPolicy.KeepsStanding`) instead of being reset and restored
    // every cadence, and the mature board replaces it once, from the same measurement.
    // 1.19.58 (independent review of the 1.19.57 build, one point fix): `HideSafeBranches` refused a branch only through
    // `CarriesAction` - "is *this node* an action" - so a branch whose own node is a plate with a renderer while a
    // *descendant* is a registered `CM_Item` was read as a proven visual and moved. The second, independent question is
    // asked beside it (`LiveActionIn(node, page)`: does anything below sit in the page's registry), and it answers true
    // when the registry or the subtree cannot be read - so an unreadable read can only leave a branch where the game put it.
    // 1.19.59 (2026-11-24, the delivery carrier of the reviewed 1.19.58 source): the five point fixes of the
    // independent review had already been written behind the 1.19.58 number, so a delivered DLL could not be told
    // apart from the reviewed one - the move half is taken at the first real move, the drawing half owns no raycast
    // and gives a button back, only the state that was really taken is put back, a taken block is not measured again
    // every frame, and one pointer sample serves the whole frame. The code is unchanged from that review build; only
    // this number moves. This number is the one source of the assembly version, the file version, the loader line,
    // the settlement save's own "version" field and the Thunderstore manifest, and every fix delivery bumps the patch
    // digit before it is built - never an old number with different code behind it.
    // 1.19.60 (2026-11-24, the recorded 2026-11-24 client session): two point fixes, each one a rule that was
    // answered at the wrong point in the pipeline.
    // (1) The public statistics row set. A client page put two seats that run no mod on the level HUD with a bare
    //     row - dashes for a weapon, zeros for a kill - because this machine's own medkit had opened a row for
    //     them in the capture store and every row in that store was projected onto the board. `Project` now asks
    //     `SquadRowEligibility` at that one boundary: this machine's own row, a row this run really received
    //     through the exchange (which the receiver-side gate has already qualified), or a seat this machine is
    //     the authority for. Not the roster, not a handshake, not how many medkits were applied, not a row of
    //     zeros and not a name. The receiver's credit stays in the store, so a trusted row that arrives late
    //     merges on top of it and no real zero and no unknown is touched.
    // (2) The client's automatic first board. `ResultEarlyBoardPolicy.Allows` gained `client`/`boundsFinal`: on a
    //     client page the early board is placed only into the strip the mature board would use (the page's own
    //     reveal has answered and the lower wall is a control it really measured), so the recorded 1151x540 at
    //     12 px no longer becomes 949x450 at 10 px one second later - the first board *is* the final board and
    //     the only thing left for the mature placement is growth. No frame count, no budget and no glyph cap is
    //     introduced anywhere, and a host page's early board is unchanged.
    // 1.19.61 (the recorded 2026-11-25 client failure page, 2560x1440): the client footer slot has one boundary, and
    // every consumer reads that one.
    // (1) The wall carries its source. `ResultClientWallGate.Observe` keeps a sample per source: tightening is
    //     immediate (the higher edge is always the safe one), relaxing needs the *same* source to read the same value
    //     on two different complete frames, and a weaker source (the layout box) can never replace a stronger one (the
    //     native slot, the rendered glyphs). `Settled` is that same two-sample question, not "the retained value did
    //     not move": the recorded 1344 -> 1334 -> 1344 oscillation authorises nothing, and a blind frame breaks the
    //     streak. That is the rule this page needs - it went 1344 -> 1334 -> about 1392, 1.19.60 relaxed to it, and the
    //     band landed at 1371 with the board at 1373 while the per-repaint check read footerTop 1338.
    // (2) The authority is the same native return position the host measures, and nothing else: the client's own
    //     `m_btnGoToLobby` laid-out rectangle (never asked whether it is clickable - on a client it permanently is
    //     not, and that is not the same as absent) and the waiting line's actually rendered glyph vertices
    //     (`textInfo.meshInfo[..].vertices`), whichever reaches higher. The layout box, another pressable control and
    //     the page's own screen-derived foot authorise nothing; with neither native source readable the page keeps the
    //     vanilla screen and is measured again, and the fail-open/F8 band is refused the same way - including the
    //     extension that would cross the wall to reach the window's foot.
    // (3) One boundary for the fit and for the per-repaint check: the client branch reports `clientBand.WallTop`, the
    //     wall the band's foot was cut from (1.19.60 reported the gate's value instead), and a standing board whose
    //     footer rises is tightened on that frame (`ResultClientStandingBand`, `MoveStandingFailureBoard`) instead of
    //     being withdrawn for a re-fit on every repaint.
    // (4) One measurement per frame and page (`ClientSlot`), and only the two named native objects - no subtree scan
    //     for unrelated or hidden text. The host failure page, the success pages, the fixed-layout contract and the
    //     scoring/protocol paths are untouched.
    // 1.19.62 (the local version of the reviewed scan-batch build): the host's estimate of how many batches a remote
    // human's confirmed Bio Tracker marks came in now fills that player's activation-count slot on the settlement
    // board - `扫描 2 次` / `scan 2x`, the form a measured count prints in - instead of the dash such a row used to
    // print. Only a row with no measured figure of its own keeps it: the holder's own readable cooldown (including a
    // counted zero) and a count that player's machine reported always win, a row without a confirmed mark stays `—`,
    // and a machine that is no longer the host draws nothing rather than the previous host's figure. `First` and
    // `Repeat` marks both open a batch, so a sweep of enemies the squad already knows counts even when neither mark
    // total moves. Nothing enters `ScanUses` / `ScanFirstMarks` / `ScanMarks`, the squad packet, the merge, the
    // settlement cache or the scoring paths, and every scanner cell the estimate does not own is unchanged. The
    // settlement comparison line reads the ledger's own figure rather than the board's answer, so it still states
    // "estimate vs the owner's count" once that count has arrived - the only case it exists for - and it is gated on
    // the same host role, so a migrated machine logs no line at all. That line is logging only: the archive write is
    // the same string it always was.
    // 1.19.63 (the delivery carrier of the reviewed 1.19.62 source): 1.19.62 is the build whose DLL is this round's
    // acceptance reference (SHA-256 F04202D8B1380B9847BC2686CEBF681E21E79F064389D3585C7901450E5BA0EB), so a delivered
    // build could not be told apart from the reviewed one. The three fixes that review left in place - the round's
    // created-enemy figure beginning on the `Generating` edge (`Spawns.Begin`), `CreditBotScan` draining the executed
    // confirmations before its sweep, and the settlement band's `figureRight` stopping short of the key hint's reserved
    // room - are unchanged, as is every other line. Only this number moves.
    // 1.19.64: the scan cell's three figures, always. Until 1.19.63 a scanner row printed its cumulative-mark
    // clause only when it differed from the first-mark clause, so a live board (the user's Survival session, the
    // Dauda row) showed `扫描 2 次 / 首次 7 只` and no cumulative figure at all. `CombatStrings.ToolScan` now
    // prints the scan count, the first marks and the cumulative marks unconditionally - equal and zero values
    // included, so a counted zero reads `0` - and a row no machine has evidence for prints the three labelled
    // placeholders (`扫描 — 次 / 首次 — 只 / 累计 — 只`) instead of the single `扫描 —` the old gate collapsed it
    // to. The board and the settlement archive read the same cell text (`ResultsLog` writes `board.Joined`), the
    // `~` estimate marker and the round estimate's own slot are untouched, and no counter, packet, merge, cache,
    // weight or title template changed: the host still estimates a remote human's batches locally and never
    // sends them.
    // 1.19.65: a client's own effective enemy damage is now spent from ONE balance per enemy instance. On a client
    // whose host has answered nothing on this build's protocol a blow it deals is not read back from the enemy (the
    // host applies it; the recorded Survival sample reads `healthBefore=20.0, healthAfter=20.0, dam=4.3`), so the
    // figure the weapon carried in was credited blow by blow: `NoteLocalOutgoing` capped each one only by the health
    // of the limb that was struck, which let five shotgun pellets carrying 6.8 each credit 34 to an enemy whose
    // readable health was 20, and `CompleteEwcDamage` had no ceiling of its own at all. `EnemyHealthBudget` is that
    // one balance per enemy instance now: opened at the health the first observation could read, shared by every
    // limb and by every weapon, never the enemy's maximum health, never a refund from a lagging or higher snapshot,
    // and aligned DOWN - crediting nothing - when this machine reads a lower health than its own balance predicts,
    // so a sync-down that already reflects the previous 7 leaves 18 for the next blow instead of 18 - 7 = 11. It is
    // re-opened only by the enemy's own confirmed lifecycle (its `Setup` edge, or a different owner behind a reused
    // pointer); no revive rule is invented without evidence and no native hook is added. The host, the merge, the
    // hit / weakspot / kill / scoring formulas, the protocol, the configuration and every other mod's path are
    // untouched, and on the host the EWC pairing still credits the residual it measured.
    // This number is the one source of the assembly version, the file version, the loader line, the settlement
    // save's own "version" field and the Thunderstore manifest, and every fix delivery bumps the patch digit
    // before it is built - never an old number with different code behind it.
    // 1.19.66 (the delivery carrier of the reviewed 1.19.65 source): the review blocked the one-way balance, because a
    // stale 20 estimated in full would drop the 7 that really happened (20 -> 13) and lock the remaining 13 for the
    // rest of the fight. Three point fixes, each one a rule answered at the wrong place: (M1) an estimate this machine
    // made for its own blow is now kept per enemy instance with the player, weapon and Scout attribution it went to, and
    // an ATTRIBUTABLE reading - one where this event's own health really moved - takes back only the estimates that
    // reading cannot support, on the total, the weapon row and the Scout row alike (a credit measured across a call is
    // confirmed and is never taken back, and an unattributed sync change still only aligns the balance without
    // crediting or withdrawing anything); (M2) the two client-side damage entrances consume a pending spawn - an enemy
    // whose damage base was unreadable at its own `Setup` - before they touch anything keyed by a damage or owner
    // pointer, so a reused pointer never inherits the previous occupant's spent balance, death scope or native credit,
    // and the consumption stays idempotent; (M3) the EWC regression is driven by the residual the production pairing
    // computes (`DamageObservation.Uncredited`) in mixed sequences with the native credit instead of a residual no
    // reading could produce. The host, the protocol, the merge and the scoring formulas are untouched. 1.19.65 is the
    // reviewed source; this number is its carrier, and the smoke suite pins it.
    // 1.19.70 (the recorded 1.19.69 Test archive): a level that began with the scanner already recharging credited
    // the player with one scan they never ran (`ReadyToStartLevel -> InLevel`, `tagging=False`, detected=7,
    // `activations=1, completions=0, repeats=0`; the r5 freeze archive holds the same 1/0/0, and r4 showed the same
    // symptom). `ScannerCooldownLedger` started from `_lastStart = NaN`, so the first cooldown it ever saw while busy
    // had nothing to compare against and was counted. An unseen busy cooldown is now the baseline and counts nothing;
    // only a start proven against a baseline - strictly later, or observed after a read idle edge before the first
    // counted scan - is an activation; an unreadable sample is still unknown and never an idle edge; and every real
    // scan is still counted, including a sweep of enemies the squad already has. That numeric rule is the whole source
    // change: display, layout, scoring, protocol, bots and remote estimates are untouched, and this number carries it.
    // 1.19.71: default settlement bounds and glyphs depend on the window, not on native page elements.
    // 1.19.72: a medical figure this machine holds no evidence for prints `?`, never a zero.
    // 1.19.73 (the recorded 1.19.72 Survival host log): the host credited a teammate no health pack at all while
    // every heal of theirs was being measured - `supply utilization: medical, giver=...` beside a
    // `heal-without-application` line - because the only pack counter was the native application bracket, and that
    // bracket exists only on the machine that opened the item. A teammate who runs no copy of this mod applies
    // theirs on their own machine, so the host never saw a bracket and the settlement cell printed `?` for a player
    // who had really used packs. The credential is now the pack itself: the resource-pack slot of that player's own
    // (synced) backpack, the game's own pack item in it (`Gear.ResourcePackFirstPerson.m_packType` = the health
    // pack) and the charges `PlayerAmmoStorage.ResourcePackAmmo.BulletsInPack` says are left - the same trio the
    // installed ForgeCore mod reads for a teammate's gear card. `MedicalPackEvidence` turns a real drop of that count
    // on the same item into one candidate set, and the heals from that player join it. Who received it is decided when
    // that set closes - the pairing window, the same player's next charge, or the frame's own flush
    // (`SupplyTracker.SettleRemotePacks` from `PanelBehaviour.Update`) - and only a set with exactly one distinct
    // receiver writes one pack, through `MedicalPackCredit.Apply`, the function the native bracket pays through too.
    // Two receivers inside one set is a conflict and is dropped: a pack for B and a syringe for A travel the same heal
    // channel and no native triple names the pack's real target, so writing both (or guessing one) is the fabrication
    // this release must not ship. A heal on its own is never a pack - `ReceiveAddHealth` is also how a syringe another
    // mod applies to a teammate travels, which is why the first attempt at this release was rejected - and nothing
    // pairs across a break: a replaced item, a changed pack kind, a refill, a failed read of that player's slot and an
    // unexplained drop all sever the wait, so a syringe's patient from a tool-pack slot can never be paid by the health
    // pack opened next. The pack this machine opened itself (its own seat, a bot it simulates, or an open bracket) is
    // refused here, so nothing is counted twice; bracket counting, efficiency attribution, the wire protocol, the
    // merge, the scoring and every other row are untouched. The closure review of this same number found the last way a
    // heal could still be paid by a pack it never received: a heal was held with no readable baseline at all (or with
    // another kind in that slot) and the first reading of a new item kept that wait, so the pack's first consumption
    // credited it. A heal is now held only while this machine holds a readable health-pack baseline for that player; the
    // first reading of an item drops anything still waiting; a read that threw is reported to the ledger as the failed
    // read it is; the whole path is refused on a machine that is not the host, so every client figure stays exactly what
    // 1.19.72 wrote; and the frame flush runs once, before `ObserveState`, because a second call with the same clock could
    // only re-read a ledger that same frame had already emptied.
    // 1.19.74: the medical column no longer turns a *counted* zero into `?`. 1.19.41-1.19.73 set the row's
    // `SelfMedicalKnown` only inside the credit itself, so a row this machine had proved received no medical pack -
    // the Survival run of 2026-12-03 16:58 printed `88.9% / 1 / 0 / ?` for a bot and `25.0% / 2 / 0 / ?` for the host's
    // own seat, on a host that opened every one of those packs in its own bracket - printed an absence instead of the
    // zero it had counted. The answer is now the run's coverage (`MedicalCoverage`, refreshed once per frame from
    // `PanelBehaviour.Update`): the host for the whole run, both pack applications and the give bracketed here, and no
    // seat from another machine in the roster. A lost fact is one this machine saw inside its own open bracket - an
    // application whose user could not be read, a native call that threw before it completed, a give that named
    // somebody other than the pack's user, a give whose receiver or amount could not be read, a proven receiver this
    // machine could not write. A giver-sourced heal with *no* bracket open (a syringe, another mod's heal) is not one
    // of them: it is counted and logged as a diagnostic, never a pack and never a
    // refusal. A remote seat in the roster, a run this machine did not begin on the level's own `Generating` edge
    // (half of it ran before this machine's first frame) and a host migration after it began all keep `?`. Nothing
    // else moves: a credited row keeps its count, a run that loses any of those facts prints `?` again, no figure is
    // invented, no packet, merge, score or other row is touched, and a run with no pack at all still prints the
    // placeholder it printed before.
    // 1.19.75 (the recorded 1.19.74 Survival run of 2026-12-03 17:45:54, reviewed and corrected): the medical row the
    // log carried was `effective=5, intended=20, uses=1, mean=25.0%` beside `intendedRel=0.2`, for a squad whose player
    // data says `"health": 25.0` - one sample, read against a denominator that was not its own. That is what the log
    // proves. The same expedition's own settlement archive (`CombatPanel-results-20261203-174554-638-r2-...-success.json`,
    // version=1.19.74) records `"A1pha"` as `selfAmmoUses=2, selfMedicalUses=0` with the cell `33.8% / 2 / 0 / 0`, i.e.
    // that row consumed two packs and received no health pack at all. Neither number proves nor disproves how many
    // medical samples that expedition held, and it cannot: the log is once-per-key and the archive keeps only the row's
    // result mean, not the per-sample ratios. So that session's sample count and its old mean are both unreconstructible
    // - the earlier "6+2" inference and the old mean it printed are withdrawn, without a replacement number.
    //
    // What the installed binaries really do, read out of this profile's own RVA map:
    //   * `Dam_PlayerDamageBase.ReceiveAddHealth` (0x16172F0) returns first thing unless this machine is the host. On the
    //     host it decodes `pkt.health.Get(this.HealthMax)` - THIS damage object's maximum, never the giver's and never a
    //     fixed 100 - adds `this.Health`, clamps with `Mathf::Min(sum, HealthMax)` and replicates a set-health. So the
    //     plan is `Get(receiver.HealthMax)`; 1.19.75's `Get(1f) * HealthMax` was the same number, and the shipping decode
    //     now calls the native form directly instead of assuming the two maxima agree. The giver's own
    //     `GiveHealth(giverAgent, amountRel)` is a relative share, not a decoded amount, and is never the denominator. A
    //     machine that is not the host samples nothing: its before/after pair is 0 because nothing happened there, and a
    //     0% read on it would be fabricated.
    //   * `PlayerAgent.GiveDisinfection` (0x1304950) applies its own write. It builds
    //     `pInfection { amount = -amountRel, mode = Add, effect = DisinfectionPack }` and calls
    //     `Dam_PlayerDamageBase.ModifyInfection(data, true, true)` (0x1616490) on the patient's own damage object in the
    //     same call, which adds the amount to `Infection` and clamps it into 0..1. Only `ReceiveModifyInfection`
    //     (0x1617900) - the network callback - passes `(data, false, true)`, and a pack this machine spends on itself, on
    //     a bot or on a teammate never reaches it. The rejected 1.19.75 candidate hooked that callback and therefore
    //     produced no sample at all for exactly the local uses this feature exists for.
    //   * That body contains no heal either: a disinfection pack does not heal as it disinfects. 1.19.74's exclusion of
    //     "the heal a disinfection pack produces" rested on an assumption the binary does not support; the exclusion is
    //     kept as a guard only, and nothing is reported as evidence for a heal that does not happen.
    //   * The give's scope is PUBLISHED only after those reads returned (`DisinfectionBracket.Enter`), and the
    //     finalizer pops exactly the frame that scope published. Before this closure the scope was assigned to the
    //     thread first: a read that threw left it standing while the finalizer got no state at all, so the guard
    //     answered for that receiver for the rest of the expedition and every later heal of theirs was filtered out
    //     of the medical figure. `Release` pops only the frame that is on top, so a nested give restores exactly the
    //     outer one. Ordinary player-sourced heals are still measured for the giver's efficiency (1.19.74 did the
    //     same), and neither the beneficiary's pack count nor a disinfection sample may come from a syringe.
    // So one disinfection pack is measured around its own give: the receiver's `Damage.Infection` before and after that
    // call, the give's own `amountRel` as the plan, one sample per call (an exception closes it with nothing left
    // pending), credited to the giver. No pairing window, no claim ledger, no `Set` decode - the native call names its own
    // effect and applies it synchronously. A station's write never comes through this call, and neither does a syringe or
    // another mod's heal. Nothing in this release writes to the game, and the protocol, the merge, the scoring, the bot
    // figures and every other cell are untouched.
    // 1.19.76: a disinfection pack is not a supply use, so it enters no supply efficiency at all. 1.19.75 measured
    // one sample per `PlayerAgent.GiveDisinfection` (RVA 0x1304950) - the give's own `amountRel` as the plan and the
    // receiver's own `Damage.Infection` before and after the call as the delivery - and wrote it to the giver's row
    // with `Record(scope.Giver, use, "disinfection")`. That sample is deleted, and with it everything that only
    // served it: `SupplyEfficiency.DisinfectionPlan`/`Removed`/`DisinfectionApplication`, the receiver's infection
    // before/after reads, the `Damage`/`Giver`/`Application` fields of the give's scope, and the close-time
    // diagnostics that reported a removal. What is left is the whole rule: a disinfection give adds no use, no
    // intended sum and no mean for the player who spent it or for the player it landed on - whether it removed
    // everything it planned, part of it, overflowed the receiver's infection, or removed nothing - and it writes no
    // 0% either. The native body is why: the give builds `pInfection { amount = -amountRel, mode = Add, effect =
    // DisinfectionPack }` and applies it with `Dam_PlayerDamageBase.ModifyInfection(data, true, true)` (RVA
    // 0x1616490) in that same call, and it contains no `AddHealth` and no health packet. An infection removal is not
    // an ammo, tool or health delivery, and averaging it beside them changed the figure the packs really earned.
    //
    // What stays, unchanged in behaviour: the give's scope and the guard it answers (`IsDisinfectionGive` through
    // `DisinfectionBracket`), so a heal that ever arrives inside the give is still never claimed as this
    // application's health pack and never becomes a 血包 on the receiver's row; the publish-last rule and the
    // nesting/exception cleanup of that bracket (a begin that threw publishes nothing, an inner close restores
    // exactly the outer give); the medical recovery afterwards (that receiver's next giver-sourced heal is measured
    // again); and the game's own effect (nothing here writes to the game). The medical arithmetic is untouched:
    // `data.health.Get(receiver.HealthMax)` with `min(health + delta, HealthMax)` and the host-only sample stay
    // exactly as 1.19.75 shipped them, so a 25-point receiver given a 0.2 share still reads plan 5, real 5, 100%.
    // Ammunition and tool uses, the give/benefit attribution, the bot's known zero, the settlement history and the
    // protocol are untouched; the ledger still counts a disinfection give as an excluded give
    // (`PackApplyLedger.NoteExcludedGive`), which is a diagnostic counter and never a value in the average.
    // 1.19.77: the medical pack the *receiving* machine could not count. A pack is counted where it is applied -
    // `SupplyTracker.EndApply` closes the native bracket and `MedicalPackCredit.Apply` writes one pack onto each proven
    // receiver's row - and that row is on the pack user's machine. The receiver's own row lives on the receiver's
    // machine, which never runs that machine's native `GiveHealth`, so its own bracket never fires: the recorded
    // 1.19.76 PE Pure client (2026-12-03, a host that runs no mod) had a teammate whose six medical packs existed only
    // as a figure on somebody else's screen, while that seat's own cell kept `?`. (The earlier cut of this number read
    // the receiver's own pack *split* as proof and set `SelfMedicalKnown` from it; that changed no figure any cell
    // printed - `CombatStrings.SupplyCell` already draws a positive medical count without the flag - and it is
    // withdrawn.) The missing direction is now a message: the machine that applied a proven native pack tells the
    // receiving seat how many medical packs it has received from it in this run (`MedicalReceipt`), in a packet of its
    // own kind on the envelope the pack kinds already use, so every existing packet keeps its shape, meaning and
    // version and a build that does not know the kind consumes it (the `SupplyKinds` precedent). The count is
    // cumulative per giver/recipient/run, so a duplicate, a re-send and a reordered packet are the same message, two
    // givers add up instead of cancelling, and no receipt can be counted on a seat other than the one it names. Only a
    // proven native application produces one (never a heal packet, never a disinfection give, never a bot, never the
    // pack's own user), and only a client whose squad host has not answered with this build puts one on the wire, while the
    // projection counts one on every machine that is not the authority: on a host nothing is added at all, and a host that
    // answers *later* in a run stops new receipts without withdrawing what that run already accepted.
    // machine keeps the count in its own cache and adds it at projection time to the row it draws for itself - a clone,
    // so the capture store, the authoritative counters, the merge rules and every other row are untouched. That row - the
    // clone, with the packs this seat received on it - is also what this seat now sends the other clients (`ProjectOwn`),
    // because "this seat consumed these packs" is that seat's own fact and those machines run no bracket for it; the
    // receiver replaces `SelfSupplyUses` from the snapshot instead of adding to it, so nothing doubles.
    //
    // 1.19.77 fence, closing the three ways that message could still be wrong. (1) The run in its envelope is the
    // *recipient's* own counter, echoed: this machine stamps only the peer run it has confirmed, the receiver accepts
    // only strict equality with its current run, and a count accrued against another of that seat's runs is refused
    // rather than relabelled - so a receipt minted in the expedition that just ended cannot land in the new one, and the
    // two machines' counters never have to agree. A receipt also may not establish or repair a sender's run (only that
    // sender's own hello, row or split may), so it cannot be used to adopt a counter of somebody's choosing. (2) A
    // roster read that came back empty - `CombatSync.Roster` answers empty when the game's own slot list cannot be read,
    // i.e. the frames in which the network is closing - is not a squad that left: `Prune` forgets nobody for it, and the
    // counts go only when a roster that answered drops that one lookup, or when a new expedition or lobby is confirmed.
    // (3) The receiving seat relays its projected own row and the split that belongs to it, with its own measured
    // counters and efficiency untouched.
    // 1.19.77 tail: the projection used to ask the send path's own question - `!localIsAuthority && !HostAnswered` - so a
    // host that answered *during* a run took every receipt this run had already proved off this machine's own row, while
    // the settlement and the archive kept the higher figure: the screen and the settlement disagreed about a pack the
    // evidence had accepted. `Project` now counts on one condition only (`!localIsAuthority` - this machine cannot
    // measure its own seat when it is the authority), and `OnMedicalReceipt` refuses every *new* entry once
    // `HostAnswered`, after the identity gates it already had and before the run fence, both of which are unchanged. The
    // send side is untouched: a client whose host has not answered still mints the receipt and the row that carries it,
    // and a host, a squad whose host answered from the start, a bot and the medical efficiency keep exactly what they
    // had. No new packet, no new field, no new wire rule.
    // 1.19.78: the scan-round figure that only the host could form now reaches the machines that draw it.
    //
    // A Bio Tracker activation is readable only on the machine holding the scanner (`Gear.EnemyScanner.m_recharging`),
    // and the grouping of one player's confirmed tags into rounds is formed only where those confirmations arrive - the
    // host (`ScanRoundEstimateLedger`). The recorded 2026-12-10 22:42 Toa failure round is that boundary end to end: the
    // local seat (A1pha) was a client, the squad host was 咸蛋超人, two teammates carried Bio Trackers, and both of their
    // rows printed `~扫描 — 次 / 首次 221 只 / 累计 349 只` and `~扫描 — 次 / 首次 369 只 / 累计 457 只` - the marks had
    // travelled, the activation count had not, because the machine that grouped it had no way to say so, and the two
    // scanner holders never answered this machine's greetings, so their own measured counts never arrived either.
    //
    // Two additive changes, both built so a peer that knows none of them keeps reading every packet it already reads:
    //
    // (1) `SyncFlags2.ScanUsesMeasured` - one bit of the second flag word, so no packet changes length. It states whether
    //     the row's `ScanUses` is a measurement read off the holder's own cooldown, which is what lets a receiving machine
    //     tell a counted zero (`扫描 0 次`) from an absence (`扫描 — 次`). Only the machine that read that cooldown sets
    //     it, and `SquadExchange.OnSnapshot` clears it at the door on every row a host relays for somebody else, so a
    //     second and third copy of one measurement keeps the number and loses the claim. `SyncProtocol.Apply` and
    //     `CombatMerge.ApplyRemote` restore `ScanUsesKnown` from that bit alone - never from the count.
    //     The *mark* figures are a statement of their own and do not ride that bit: at the boundary this release
    //     introduces - one description measured the count, the other counted the marks - `SyncProtocol.Combine`,
    //     `SyncProtocol.Apply` and `CombatMerge.ApplyRemote` keep the observed first and cumulative marks by their own
    //     magnitude in either arrival order, because the machine that read the cooldown very often sees no native
    //     confirmations at all (the recorded row is 221/349 against 0/0). Every pair that does not cross that boundary
    //     keeps the released branch exactly, and a later report can never re-label a measured count as an estimate.
    // (2) `SyncProtocol.KindScanRoundEstimate` = 5, a body of `ulong owner + uint rounds + uint senderRun` (the third field
    //     fills the tail padding the first two left, so the body is still 16 bytes), in a packet of its own kind in
    //     the same envelope. `SquadExchange.HostRows` sends the figure the host's own ledger holds for that player, beside
    //     the row, at the cadence a host already sends rows; `ScanRoundEstimateInbox` keeps it per described player, and
    //     `SquadExchange.OnScanRoundEstimate` takes it only from the roster's host, only for a roster member, never for
    //     this machine's own row and never on a machine that is itself the host. Two counters fence it and neither is read
    //     from this machine's own: the envelope carries *this machine's* run, echoed back by the sender, and the body's
    //     `senderRun` must equal the counter this machine's handshake already holds for that peer - strictly, adopting
    //     nothing, so a grouping never establishes, advances or repairs any peer's counter. The body's half is the one an
    //     envelope cannot supply: when the host begins a new run of its own this machine's counter does not move, so only it
    //     keeps the previous host run's late figure from standing in for the smaller one the new run has grouped. The box is
    //     emptied by a new expedition, a new lobby, a departure, an authority change and a recovered host restart (an
    //     unreadable roster empties nothing, and the display keeps reading what it accepted through the placeholder frames).
    //     `ScanRoundEstimateInbox.Display` applies the host ledger's own rule: a measured count, a counted zero included,
    //     always wins, so the grouping only fills a slot that has nothing measured behind it - and the cell prints it
    //     with the `~` the rest of the sheet uses, because it was formed on another machine.
    //
    // Nothing else moves. `ScanUses`, `ScanFirstMarks` and `ScanMarks` are never written by the grouping, no mark total is
    // ever turned into a round count, no packet of kinds 1-4 changes shape or meaning, `SyncSnapshot` gains no member,
    // no merge or settlement-cache rule mentions the figure, and the scoring path still uses first marks alone. A host's
    // own board prints the same number it printed before, without the marker, because there the figure is its own ledger's
    // grouping rather than a number that arrived over the wire.
    //
    // 1.19.79: the medical pack a *modded host* applied had no witness at all.
    //
    // 1.19.77 sent the receipt only from a client whose squad host runs no mod, and 1.19.78 stopped taking a new one once
    // that host answered. Both gates came from one wrong premise: that a host which answers with this build describes
    // every seat itself. It measures every row, but it cannot describe a row *to its holder* - `OnSnapshot` caches a row
    // about this machine and `Project` merges it with `own = true`, and `CombatMerge.ApplyRemote` never takes
    // `SelfSupplyUses` from a received snapshot; `OnSupplyKinds` refuses a split about this machine's own row at the door.
    // So a seat that a modded host healed kept the `?` of an unmeasured kind, in both directions (the host's own row did
    // not see a client's pack either). On the 1.19.78 Survival line r6 printed `?`, r8 printed `1`, four `Empty` windows
    // were ammo, and no usable host answer existed - three separate facts, none of which named a missing pack.
    //
    // The receipt now travels from a host as well, and is taken whatever the squad's host answered. Nothing else about it
    // moves: the giver must be the sender, the receiver must be this machine's own seat, the named run must be this
    // machine's current one exactly, the sender's own run must already be known, the highest count per giver wins inside a
    // run, a reordered or duplicate packet adds nothing, an empty roster clears nothing, and a confirmed new expedition, a
    // new lobby or a new host still drops the ledger. Two gates close the abuses the old ones hid:
    //
    //   * only an application whose `Owner` is this machine's own player mints a receipt - `ApplyPackBot` runs the same
    //     native bracket with the bot as the owner, and this machine may not claim a bot's application as its player's;
    //   * the received count is projected onto this machine's own row on *every* machine, the authority included, because
    //     the two sources are disjoint by construction: a receipt's giver is remote (`IsUsable` refuses giver == receiver)
    //     and the native credit only writes a receiver that is not the pack's user. A self-application is never a receipt
    //     and a remote application is never a bracket, so the number cannot double.
    //
    // A host's own row therefore changes: it now carries the packs clients applied to it, which no native call on that
    // machine ever observed. Nothing is written to the capture store, no split of another machine's figures is taken, the
    // medical efficiency and its giver-side formula are untouched, and no packet changes shape: the kind, the body and the
    // protocol version (8) are exactly what 1.19.77 sent. A 1.19.77/78 peer still refuses or withholds this packet by its
    // own old rule, so a mixed lobby degrades to precisely the 1.19.78 behaviour rather than to a wrong figure.
    // 1.19.80: a packet minted in an expedition this machine has left could be read as the next one's.
    //
    // The fence used to be the per-peer association only, and `Reset()` wiped it - on a lobby change, on a new expedition and
    // on a change of host. The first packet after such a reset was therefore "the first this machine ever had from that
    // sender" and adopted whatever run it named, so a row, a split or a hello of the run just left landed in the new board
    // and settlement (the 2026-12-15 Toa rounds). The two machines count their own expeditions, so nothing may compare them:
    // a peer in its own run 1 is a legal peer of a machine in run 7, and this release reads the local counter only to tell
    // one run of *this* machine from the next.
    //
    // What the exchange keeps now is one note per sender - the highest counter it ever took *figures* at, and the run of this
    // machine that saw it - plus, kept apart from that note, the numbers this machine already took figures at in runs of its
    // own that have ended. `Reset()` keeps both: what a lobby, a run or a host change forgets is the association (who
    // answered, when they were asked), never what that machine already said. Figures (a row, a split) are taken only at that
    // counter *while this machine is still in the run that took it*, at a newer one, or - inside the run that saw it, and only
    // for a number this machine has never taken from that sender - after the released 3-refusal/3-second insistence that a
    // genuine restart needs. A number of an ended run is refused however often it is repeated and however long it waits: the
    // released insistence path used to adopt it and the row of the run this machine had left with it, because the single note
    // had already been overwritten by the newer run. An equal counter is refused once this machine has moved on even if it
    // once watched that counter rising: that note outlived the run which earned it, and the same packet was then taken again
    // in every run after. A hello moves the *association* only - it is never what establishes or advances the note about
    // figures - so the medical receipt and the scan-round grouping of a peer whose counter has not moved stay reachable (both
    // are fenced by this machine's own run in their own handlers), and no greeting can open the door to figures. The fence
    // decides before the peer's liveness is refreshed, so a refused packet cannot keep a route warm. The transport queue
    // records the run a packet was *received* in - read before the bytes are decoded - and drops it when the main thread
    // has moved on, which closes the already-queued crossing; in-frame packets share the frame's counter and are untouched.
    //
    // Boundary, stated rather than papered over: the wire has no expedition identifier, so a peer that genuinely restarted
    // to a counter this machine already took figures at *above* is indistinguishable from a straggler of that run, and is
    // heard again once its own counter passes that mark. No snapshot, split or packet of 1.19.79 or older changes shape or
    // meaning - a 1.19.79 peer keeps working exactly as it did, with that one boundary.
    //
    // 1.19.80 (second change): the penetration rate - the average number of distinct enemies one hitting pellet passed
    // through. Only a player's own machine can observe it, so a peer reports its own row directly in a new kind 6 packet
    // (`PenetrationReport`): its own lookup, the pair (distinct enemies summed over hitting pellets / pellets that hit),
    // its own run counter, and up to three per-weapon pairs matched by (slot, archetypeId, gearCategory). `SenderRun` is
    // compared with the handshake and never adopted, the envelope carries the recipient's run, and the receiving inbox
    // (`PenetrationReportInbox`, bounded at 8 senders) only feeds the display projection of a remote row - a machine
    // never writes its own row from a report. Same-enemy limbs share one enemy key inside a pellet (counted once) while
    // one pellet through several enemies counts each and separate pellets count separately; a pellet that hit nothing is
    // not in the denominator, so the figure is never below 1.00x. A window in which any hitting pellet's target could
    // not be read is not counted at all (a mixed sample is never guessed from the part that was readable), the figure
    // shows as a dash and is archived as null + observed:false; a 1.19.79 or older peer sends none of this, so its rows
    // stay unknown (dash / null), never zero. The HUD pellet column gains a fourth field (`穿透率 / Pierce`), the
    // settlement board shows the total beside the hit rate and each slot's own rate after its pellet triple, with row
    // labels that name the new field in both languages on both outcomes, and the score is untouched. The settlement
    // archive keeps every released key and value exactly as 1.19.79 wrote them (hit rate as the percentage alone,
    // primary/secondary pellets as the released triple or single dash; keys stay the localised 1.19.79 row names) and
    // writes the penetration figures only under the new keys `penetration{ total, primary, secondary }` and
    // `weapons[].penetrationHits / penetrationPellets / penetrationObserved`. SyncSnapshot shape, split packets, kinds
    // 1-5 and protocol version 8 are unchanged; the new kind rides beside them and an older peer discards it.
    //
    // W4 (still 1.19.80): the pair follows the ordinary row a machine already sends that peer for its own seat - after
    // `HostRows` on a host, after the own snapshot on a client, one pair per peer - and is minted from that same `own`
    // row and slot selection, so a receiver holding no cached row for the seat yet no longer refuses the first round or
    // the round after a swap. A cached row for the seat is not proof by itself: `SnapshotCache.TryGetFrom` exposes one
    // source's copy at exactly one generation, and both the door and the read (`HasOwnRow`) require the row that
    // peer's own machine stated in the run the pair names - a host's relayed copy, or another generation's copy, cannot
    // stand in for it. When a peer actually changes generation, or a genuine rollback restart is taken at its word, the
    // old penetration cache for that sender is dropped (`ConfirmSenderRun` / `ForgetRestartedRun`) and the restarted
    // peer's own new pair is accepted in its new run. On a rollback adoption inside the same run the superseded higher
    // counter is remembered as a number never adopted again, so a delayed greeting, row or pair of that superseded run
    // (numerically higher than the confirmed new counter) cannot overwrite it. Both halves - the newest note and the
    // past numbers - live in one bounded ledger per sender (one table, at most MaxEvidence=16, a fixed 8-slot ring
    // for the past numbers); eviction removes the whole ledger, prefers a seat not heard in the current session and
    // allocates no per-key list, so an evicted lookup coming back is a newcomer and is never ruled by a stale number
    // left behind in a side table. `CombatSync.SquadTotal` answers its absence cases (host, or client with no host
    // total and nobody answered) before projecting any rows.
    //
    // v8 boundary shared by both changes: the wire has no expedition identifier and each machine counts its own runs
    // from 1, so a peer that genuinely restarted into a counter this machine already took figures at from above (both
    // ends restarting and colliding included) is indistinguishable from a straggler of that run and is heard again
    // only once its own counter passes that mark; the two counters are never compared.

    // 1.19.91: F8 is visibility only. The toggle writes ShowPanel/ShowResultOverlay and saves; HawCore's
    // poller echoes that save back as ConfigReloaded, and ApplyConfig used to invalidate the HUD anchor and
    // settlement board on every echo, so each show waited out a fresh anchor settle round. The layout
    // signature ignores those two switches; real geometry/layout edits still re-anchor as before.
    // 1.19.97: the medical pack count is shown as the confirmed integer count; the two display formatters no
    // longer prefix a positive or host-observed medical figure with a lower-bound mark. Unknown stays `?`, a
    // covered zero stays 0, and the dedup/host-authority/overlap rules are unchanged.
    // 1.19.98: when HawCore exposes its built-in single-death attribution, CombatPanel and KillFeed
    // share the host's one kill event. Legacy death hooks yield while that sink is live, and a client
    // with trusted host v8 kill rows never adds the same kill twice.
    // 1.19.99: the panel now compiles against HawCore's shared stats types and declares HawCore >=1.3.17.
    // Closing the panel UI only closes the UI; the shared collection/ledger/Squad v8 exchange stays in HawCore.
    // 1.19.101: a complete, self-consistent supply split (ammo and tool confirmed, recorded total equal to the
    // kinds sum, medical recorded as 0) now shows the recorded medical 0; a withdrawn or missing medical fact
    // still shows `?`. Display-only projection; the panel requires HawCore >=1.3.24 (1.3.23 lacks the new
    // display API), the wire protocol is unchanged and teammates are not forced onto one version.
    internal const string Version = "1.19.101";
}
