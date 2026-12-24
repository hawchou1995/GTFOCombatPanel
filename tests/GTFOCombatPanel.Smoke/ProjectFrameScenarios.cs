// The scoped projection (`SquadExchange.Project(..., ProjectionFrame)`) may only ever be used for the one
// refresh that owns the frame. These cases drive it against a detached `Project(...)` built from the same
// state, one frame at a time, and compare EVERY field the HUD reads - including the ones that can change while
// slot and archetype id stay the same (name, category, name authority).
using System;
using System.Collections.Generic;
using HawChow.GTFOCombatPanel;

internal static partial class Program
{
    private static void RunProjectFrameScenarios()
    {
        ScenarioSwapAwayAndBack();
        ScenarioReorderAndLeave();
        ScenarioRegarAndSameIdDifferentIdentity();
        ScenarioRetainedRowsAreDetached();
        ScenarioLocalRowAndAuthority();
        ScenarioChangingFrames();
        ScenarioProjectionListIsReused();
    }
    // ---- fixtures ---------------------------------------------------------------------------------
    private static CombatPlayer[] Seats(ulong seed, int count)
    {
        var seats = new CombatPlayer[count];
        for (int i = 0; i < count; i++)
        {
            var player = new CombatPlayer(0x9000UL + seed + (ulong)i)
            {
                DisplaySlot = i,
                Name = "Seat" + i,
                StatisticsAvailable = true,
            };
            player.Weapon(0, (uint)(400 + i), "Primary", 16u, true);
            player.Weapon(1, (uint)(500 + i), "Special", 17u, true);
            player.Total.AddEnemyDamage(10 + i, false);
            player.Total.AddAccuracy(4, 3, 2, false);
            seats[i] = player;
        }
        return seats;
    }

    // Every field the HUD prints, plus the weapon set, compared without touching the formatter's internals.
    private static string Difference(CombatPlayer expected, CombatPlayer actual)
    {
        if (expected == null || actual == null) return expected == actual ? null : "null row";
        if (expected.Lookup != actual.Lookup) return "lookup";
        if (expected.DisplaySlot != actual.DisplaySlot) return "slot";
        if (!string.Equals(expected.Name, actual.Name, StringComparison.Ordinal)) return "name";
        if (expected.StatisticsAvailable != actual.StatisticsAvailable) return "availability";
        if (expected.SupportRole != actual.SupportRole) return "role";
        if (expected.Total.EnemyDamage != actual.Total.EnemyDamage) return "damage";
        if (expected.Total.FriendlyFireDamage != actual.Total.FriendlyFireDamage) return "friendly";
        if (expected.Total.ShotsFired != actual.Total.ShotsFired) return "shots";
        if (expected.Total.Hits != actual.Total.Hits) return "hits";
        if (expected.Total.WeakspotHits != actual.Total.WeakspotHits) return "weakspot";
        if (expected.Total.SquadDamageEstimated != actual.Total.SquadDamageEstimated) return "estimated";
        int expectedWeapons = 0, actualWeapons = 0;
        foreach (WeaponCombatStats _ in expected.Weapons) expectedWeapons++;
        foreach (WeaponCombatStats _ in actual.Weapons) actualWeapons++;
        if (expectedWeapons != actualWeapons) return "weapon count " + expectedWeapons + " vs " + actualWeapons;
        foreach (WeaponCombatStats weapon in expected.Weapons)
        {
            WeaponCombatStats other = actual.FindWeapon(weapon.Slot, weapon.ArchetypeId);
            if (other == null) return "weapon " + weapon.Slot + "/" + weapon.ArchetypeId + " missing";
            if (!string.Equals(weapon.Name, other.Name, StringComparison.Ordinal)) return "weapon name";
            if (weapon.GearCategoryId != other.GearCategoryId) return "weapon category";
            if (weapon.NameAuthoritative != other.NameAuthoritative) return "weapon authority";
        }
        return null;
    }

    // Projects the same measured list both ways and reports the first field that differs.
    private static string Compare(SquadExchange scoped, SquadExchange.ProjectionFrame frame,
        List<CombatPlayer> measured, ulong local, bool authority, string label)
    {
        List<CombatPlayer> detached = scoped.Project(measured, local, authority);
        frame.Begin();
        List<CombatPlayer> reused = scoped.Project(measured, local, authority, frame);
        if (detached.Count != reused.Count) return label + ": row count " + detached.Count + " vs " + reused.Count;
        for (int i = 0; i < detached.Count; i++)
        {
            string difference = Difference(detached[i], reused[i]);
            if (difference != null) return label + ": row " + i + " differs in " + difference;
        }
        return null;
    }

    private static CombatPlayer RowFor(List<CombatPlayer> rows, ulong lookup)
    {
        for (int index = 0; index < rows.Count; index++)
            if (rows[index] != null && rows[index].Lookup == lookup) return rows[index];
        return null;
    }

    // ---- 1. A -> B -> A: the same frame slot is handed a different player twice ---------------------------------
    private static void ScenarioSwapAwayAndBack()
    {
        var exchange = new SquadExchange();
        var frame = new SquadExchange.ProjectionFrame();
        CombatPlayer[] seats = Seats(1UL, 3);
        var order = new List<CombatPlayer>(seats);
        string first = Compare(exchange, frame, order, seats[0].Lookup, true, "swap/initial");
        order.Reverse();                                             // B, C, A in the same slots
        string second = Compare(exchange, frame, order, seats[0].Lookup, true, "swap/reversed");
        order.Reverse();                                             // back to A, B, C
        string third = Compare(exchange, frame, order, seats[0].Lookup, true, "swap/restored");
        // The gate itself must be observable: the frame slot held A, then C, so the row object for A may not be
        // handed out for C. A case that passed only because every projection cloned would prove nothing here.
        frame.Begin();
        List<CombatPlayer> before = exchange.Project(order, seats[0].Lookup, true, frame);
        CombatPlayer seenBefore = RowFor(before, seats[0].Lookup);
        order.Reverse();                                             // A's seat is now C's
        frame.Begin();
        List<CombatPlayer> after = exchange.Project(order, seats[0].Lookup, true, frame);
        CombatPlayer seenAfter = RowFor(after, seats[0].Lookup);
        order.Reverse();
        Check(first == null && second == null && third == null,
            "projection frame: a seat handed a different player and then the original again matches a detached projection every time ("
            + (first ?? second ?? third ?? "all equal") + ")");
        Check(seenBefore != null && seenAfter != null && !ReferenceEquals(seenBefore, seenAfter)
            && string.Equals(seenAfter.Name, seats[0].Name, StringComparison.Ordinal)
            && string.Equals(RowFor(after, seats[2].Lookup)?.Name, seats[2].Name, StringComparison.Ordinal),
            "projection frame: a seat whose occupant changed is a new row object carrying the new occupant's name, never the previous occupant's");
    }

    // ---- 2. roster reorder and a seat leaving ----------------------------------------------------------------
    private static void ScenarioReorderAndLeave()
    {
        var exchange = new SquadExchange();
        var frame = new SquadExchange.ProjectionFrame();
        CombatPlayer[] seats = Seats(2UL, 4);
        var order = new List<CombatPlayer> { seats[2], seats[0], seats[3], seats[1] };
        string reordered = Compare(exchange, frame, order, seats[0].Lookup, true, "reorder");
        order.RemoveAt(1);                                           // one seat leaves the roster
        string left = Compare(exchange, frame, order, seats[0].Lookup, true, "leave");
        order.Add(seats[1]);                                         // and comes back at the end
        string returned = Compare(exchange, frame, order, seats[0].Lookup, true, "return");
        Check(reordered == null && left == null && returned == null,
            "projection frame: reordering the roster, losing a seat and getting it back all match a detached projection ("
            + (reordered ?? left ?? returned ?? "all equal") + ")");
    }

    // ---- 3. re-gear, and the same slot+id with a new name / category / authority bit ------------------------
    private static void ScenarioRegarAndSameIdDifferentIdentity()
    {
        var exchange = new SquadExchange();
        var frame = new SquadExchange.ProjectionFrame();
        CombatPlayer[] seats = Seats(3UL, 2);
        var order = new List<CombatPlayer>(seats);
        Compare(exchange, frame, order, seats[0].Lookup, true, "regar/prime");

        // The remote row loses its special and gains a class weapon: the old pair must not survive.
        seats[1].Weapon(2, 700u, "Class", 18u, true);
        string added = Compare(exchange, frame, order, seats[0].Lookup, true, "regar/add");

        // Same slot AND the same archetype id, but the human name, the category and the authority bit all move.
        seats[1].Weapon(0, 401u, "Renamed", 33u, false);
        string renamed = Compare(exchange, frame, order, seats[0].Lookup, true, "regar/same-id-new-identity");

        Check(added == null && renamed == null,
            "projection frame: a re-gear and a same-slot/same-id weapon whose name, category and authority changed both match a detached projection ("
            + (added ?? renamed ?? "all equal") + ")");
        // Which branch decided must also be visible. A further move of the same two fields must hand out a new row,
        // while the frame that follows it - nothing moved - must hand out the very instance it just created.
        frame.Begin();
        List<CombatPlayer> primed = exchange.Project(order, seats[0].Lookup, true, frame);
        CombatPlayer was = RowFor(primed, seats[1].Lookup);
        seats[1].Weapon(0, 401u, "Renamed again", 34u, true);
        frame.Begin();
        List<CombatPlayer> moved = exchange.Project(order, seats[0].Lookup, true, frame);
        CombatPlayer now = RowFor(moved, seats[1].Lookup);
        frame.Begin();
        List<CombatPlayer> steady = exchange.Project(order, seats[0].Lookup, true, frame);
        WeaponCombatStats weapon = now?.FindWeapon(0, 401u);
        Check(was != null && now != null && !ReferenceEquals(was, now) && ReferenceEquals(RowFor(steady, seats[1].Lookup), now)
            && weapon != null && string.Equals(weapon.Name, "Renamed again", StringComparison.Ordinal)
            && weapon.GearCategoryId == 34u && weapon.NameAuthoritative,
            "projection frame: a moved name/category/authority allocates a new row, never writing over the row the previous poll handed out, while the unchanged frame after it reuses that row");
    }

    // ---- 4. rows handed to a caller that RETAINS them must stay detached ------------------------------------
    private static void ScenarioRetainedRowsAreDetached()
    {
        var exchange = new SquadExchange();
        var frame = new SquadExchange.ProjectionFrame();
        CombatPlayer[] seats = Seats(4UL, 2);
        var order = new List<CombatPlayer>(seats);
        List<CombatPlayer> retained = exchange.Project(order, seats[0].Lookup, true);   // the settlement path
        string before = Difference(retained[0], seats[0].Clone());

        frame.Begin();
        exchange.Project(order, seats[0].Lookup, true, frame);                          // the HUD refresh that follows
        seats[0].Total.AddEnemyDamage(250, false);                                     // and a live change
        frame.Begin();
        exchange.Project(order, seats[0].Lookup, true, frame);

        string after = Difference(retained[0], retained[0].Clone());
        Check(before == null && after == null && retained[0].Total.EnemyDamage < 250,
            "projection frame: rows handed to a retaining caller are never rewritten by a later HUD refresh ("
            + (before ?? after ?? "retained row still detached") + ")");
    }

    // ---- 5. this machine's own row and the authority answer ------------------------------------------------
    private static void ScenarioLocalRowAndAuthority()
    {
        var exchange = new SquadExchange();
        var frame = new SquadExchange.ProjectionFrame();
        CombatPlayer[] seats = Seats(5UL, 3);
        var order = new List<CombatPlayer>(seats);
        string own = Compare(exchange, frame, order, seats[1].Lookup, true, "local/own-row");
        string client = Compare(exchange, frame, order, seats[1].Lookup, false, "local/client");
        Check(own == null && client == null,
            "projection frame: this machine's own row and both authority answers match a detached projection ("
            + (own ?? client ?? "all equal") + ")");
    }

    // ---- 6. changing frames, the live shape ----------------------------------------------------------------
    private static void ScenarioChangingFrames()
    {
        var exchange = new SquadExchange();
        var frame = new SquadExchange.ProjectionFrame();
        CombatPlayer[] seats = Seats(6UL, 4);
        var order = new List<CombatPlayer>(seats);
        string failure = null;
        for (int tick = 0; tick < 32 && failure == null; tick++)
        {
            seats[tick % 2].Total.AddEnemyDamage(1.5 + tick % 3, false);
            seats[tick % 2].Total.AddAccuracy(2, 1, tick % 2, false);
            failure = Compare(exchange, frame, order, seats[0].Lookup, true, "changing/frame " + tick);
        }
        Check(failure == null,
            "projection frame: 32 changing frames keep matching a detached projection ("
            + (failure ?? "all equal") + ")");
        // And on the live shape the reuse must be the rule, not the exception: with the roster and the gear
        // unchanged across two polls, the frame hands back the same row objects.
        frame.Begin();
        List<CombatPlayer> first = exchange.Project(order, seats[0].Lookup, true, frame);
        var firstRows = new CombatPlayer[first.Count];
        for (int index = 0; index < firstRows.Length; index++) firstRows[index] = first[index];
        frame.Begin();
        List<CombatPlayer> second = exchange.Project(order, seats[0].Lookup, true, frame);
        bool same = firstRows.Length == second.Count && second.Count > 0;
        for (int index = 0; same && index < firstRows.Length; index++) same = ReferenceEquals(firstRows[index], second[index]);
        Check(same,
            "projection frame: an unchanged frame reuses the rows it already owns, so the reuse path is live and not a Clone in disguise");
    }

    // ---- 7. the returned list itself is reused across frames, never carrying a stale row ---------------------
    private static void ScenarioProjectionListIsReused()
    {
        var exchange = new SquadExchange();
        var frame = new SquadExchange.ProjectionFrame();
        CombatPlayer[] seats = Seats(7UL, 3);
        var firstInput = new List<CombatPlayer> { seats[0], seats[1], seats[2] };
        frame.Begin();
        List<CombatPlayer> first = exchange.Project(firstInput, seats[0].Lookup, true, frame);
        var secondInput = new List<CombatPlayer> { seats[1] };
        frame.Begin();
        List<CombatPlayer> second = exchange.Project(secondInput, seats[0].Lookup, true, frame);
        bool sameList = ReferenceEquals(first, second);
        bool onlySecondInput = second.Count == 1
            && second[0] != null && second[0].Lookup == seats[1].Lookup
            && RowFor(second, seats[0].Lookup) == null && RowFor(second, seats[2].Lookup) == null;
        List<CombatPlayer> detachedA = exchange.Project(firstInput, seats[0].Lookup, true);
        List<CombatPlayer> detachedB = exchange.Project(firstInput, seats[0].Lookup, true);
        bool detachedIndependent = !ReferenceEquals(detachedA, detachedB);
        Check(sameList && onlySecondInput && detachedIndependent,
            "projection frame: Begin+Project reuses the returned List, the second frame carries only its own rows, and detached projections keep independent lists ("
            + "sameList=" + sameList + ", onlySecondInput=" + onlySecondInput + ", detachedIndependent=" + detachedIndependent + ")");
    }
}
