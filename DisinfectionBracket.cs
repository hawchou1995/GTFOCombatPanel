using System;

namespace HawChow.GTFOCombatPanel;

// 1.19.76: one thread's disinfection gives, and when one of them may be *published* at all.
//
// `PlayerAgent.GiveDisinfection` is bracketed by a prefix that opens the give's scope and a finalizer that closes it.
// The scope is what `SupplyTracker.IsDisinfectionGive` answers with, and that answer refuses a heal of this thread:
// `CaptureHealth` returns the marked change and `CompleteHealth` never measures it. So publishing a scope is a fact
// the rest of the expedition reads, and it may only be published once the give can name the receiver it answers for.
//
// Nothing is measured through this bracket. A disinfection pack is not a supply use - the native give hands out no
// ammo, no tool and no health - so 1.19.76 reads no infection around the call and writes no sample for it: the frame
// is a guard and only a guard, and `BeginDisinfection` opens it for the sole reader below.
//
// Two ways the earlier form got that wrong, both of them about a begin that threw:
//
//   * it assigned the scope to this thread's bracket BEFORE the give's own read returned (that read is the receiver
//     the guard has to answer for; in 1.19.75 it was also the receiver's infection). A read that threw (a nulled
//     agent, an owner this machine cannot read) therefore left the scope standing, and the prefix that caught it
//     handed the finalizer nothing - so the finalizer's own pop never ran. From that point `IsDisinfectionGive`
//     answered true for that receiver for the rest of the expedition, and every later `ReceiveAddHealth` for that
//     same receiver was filtered out of the medical measurement: a throw in one give stopped that player's heals
//     being measured at all.
//   * a give can nest (a heal that itself spends a pack). Popping must restore exactly the previous frame, so an
//     inner begin that failed cannot clear an outer give's scope, and a close can never pop a frame that is not
//     the one on top.
//
// `Enter` is both rules at once, and it is the only way `SupplyTracker` opens one: the frame is captured first, the
// caller's read (when the give still has one) runs while NOTHING is published, and the frame is published only when
// that read returned. A read that threw takes back exactly the frame it captured - an outer give's scope is left as
// it was found. 1.19.76 publishes a frame with no read at all, from the receiver it already resolved.
//
// Plain state, no game types: the supply suite drives this file as the production rule rather than a copy of it
// (`SupplyTracker` holds one instance per thread and calls it), and the built bodies are constrained by
// `tests\GTFOCombatPanel.Supply\DisinfectionWiringScenarios.cs`.
public sealed class DisinfectionBracket
{
    // One give: the receiver it landed on, and whether this thread's bracket is currently answering with it.
    public sealed class Frame
    {
        internal Frame(ulong receiver) { Receiver = receiver; }

        internal Frame Previous;

        // The receiver the give landed on, read once (`SNet_Player.Lookup`) so the guard compares numbers. A give
        // whose receiver could not be named carries `0` and matches nobody: it can be measured (or not), but it can
        // never answer for some other player's heal.
        public ulong Receiver { get; private set; }

        public bool Published { get; private set; }

        internal void Mark(bool published) { Published = published; }
    }

    private Frame _top;

    // The innermost frame this thread is inside, or `null` when it is inside no give at all.
    public Frame Top => _top;

    public int Depth
    {
        get
        {
            int depth = 0;
            for (Frame frame = _top; frame != null; frame = frame.Previous) depth++;
            return depth;
        }
    }

    // A frame nobody can see yet: `Capture` publishes nothing, so a caller that never reaches `Publish` (because its
    // own read threw) leaves no trace in this bracket.
    public Frame Capture(ulong receiver) => new Frame(receiver);

    // The one sequence a give uses. `read` runs unpublished; if it returns, the frame becomes the innermost one; if
    // it throws, this frame is taken back (a no-op when it was not published) and the exception continues, so the
    // caller's own catch sees the same failure it would have seen without a bracket at all.
    public Frame Enter(ulong receiver, Action read)
    {
        Frame frame = Capture(receiver);
        try
        {
            if (read != null) read();
        }
        catch (Exception)
        {
            Release(frame);
            throw;
        }
        Publish(frame);
        return frame;
    }

    // Pushes a captured frame. Publishing twice is refused rather than stacking one frame on top of itself.
    public bool Publish(Frame frame)
    {
        if (frame == null || frame.Published) return false;
        frame.Previous = _top;
        _top = frame;
        frame.Mark(true);
        return true;
    }

    // Pops a frame, and only while it is the one on top: an inner give that closed already, a frame whose begin
    // never published, and a stale frame from a reset all answer false instead of popping somebody else's scope.
    public bool Release(Frame frame)
    {
        if (frame == null || !frame.Published) return false;
        if (!ReferenceEquals(_top, frame)) return false;
        _top = frame.Previous;
        frame.Previous = null;
        frame.Mark(false);
        return true;
    }

    // Is this thread inside a give for that receiver? Only a published frame answers, and a give with no readable
    // receiver (`0`) answers for nobody - the same two bounds the guard in `SupplyTracker` had, taken from the
    // bracket itself so there is one place where they live.
    public bool Inside(ulong receiver)
    {
        if (receiver == 0UL) return false;
        for (Frame frame = _top; frame != null; frame = frame.Previous)
            if (frame.Published && frame.Receiver == receiver) return true;
        return false;
    }

    // Forget everything this thread was inside. Only used with the expedition: the frames themselves are marked
    // unpublished, so a scope that still reaches its finalizer afterwards releases nothing.
    public void Clear()
    {
        for (Frame frame = _top; frame != null;)
        {
            Frame previous = frame.Previous;
            frame.Previous = null;
            frame.Mark(false);
            frame = previous;
        }
        _top = null;
    }
}
