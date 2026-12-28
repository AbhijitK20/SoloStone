using System;
using System.Collections.Generic;

// Flip All (owner 2026-10-29): a native button on the pack-opening screen reveals a single pack's remaining face-down cards
// one after another. Each step is the native click path (PackOpeningCard.ForceReveal -> OnPress: sound, rarity FX,
// OnCardRevealed, native Done after the last). Retail has no single-pack reveal-all (Space reveals one random card with
// QuickOpen); many packs go through native mass opening, whose highlights screen has its own Reveal All. Nothing here
// touches the save: the pack was committed before the animation (BeginNativePack) and native Done still acknowledges it
// (CompleteNativePackReveal). Pure sequencing and text: no Unity or client types, so it needs no client references to
// compile.
internal static class PackFlipText
{
    internal const string ButtonLabel = "Flip All", ButtonObject = "SoloStoneFlipAllButton", ButtonId = "pack.flip-all";
}

// One hidden card as the native director has it this frame.
internal struct PackFlipCard
{
    // Ready, reveal enabled and input enabled: a click on it would reveal it now. All five are Live once the pack has landed.
    internal bool Live;
    internal bool Revealed;
    // Screen x: a run flips left to right.
    internal float Order;
    internal PackFlipCard(bool live, bool revealed, float order) { Live = live; Revealed = revealed; Order = order; }
}

internal enum PackFlipStep { Idle, Wait, Reveal }

// Per committed reveal (owner = the native director our transaction armed; the client makes a new one per pack).
// Interrupting is free: a new owner, no owner (scene left, Done, quit) or no face-down card ends the run; the save never
// depends on it. A card that stays face down after its reveal stalls the run for this pack: the player clicks it.
internal sealed class PackFlipSequence
{
    internal const float StaggerSeconds = 0.35f;     // between flips: each card's own reveal sound and FX still read
    private object owner;
    private bool running, stalled;
    private float next;
    private readonly HashSet<int> attempted = new HashSet<int>();

    internal bool Running => running;
    internal bool Stalled => stalled;

    // Every card present, Live, and at least one still face down.
    internal static bool Landed(IReadOnlyList<PackFlipCard> cards)
    {
        if (cards == null || cards.Count == 0) return false;
        bool faceDown = false;
        foreach (var card in cards) { if (!card.Live) return false; faceDown |= !card.Revealed; }
        return faceDown;
    }

    // The leftmost face-down card (native index on ties), or -1.
    internal static int NextCard(IReadOnlyList<PackFlipCard> cards)
    {
        int best = -1;
        for (int i = 0; i < (cards?.Count ?? 0); i++)
            if (cards[i].Live && !cards[i].Revealed && (best < 0 || cards[i].Order < cards[best].Order)) best = i;
        return best;
    }

    // The button shows while this pack has landed with cards face down, no run is going, and nothing covers the screen.
    internal bool ButtonVisible(object director, IReadOnlyList<PackFlipCard> cards, bool paused) =>
        director != null && ReferenceEquals(director, owner) && !running && !stalled && !paused && Landed(cards);

    // The button's press: starts at once. False when there is nothing to flip.
    internal bool Start(object director, IReadOnlyList<PackFlipCard> cards, float now)
    {
        Own(director);
        if (director == null || running || stalled || !Landed(cards)) return false;
        running = true; next = now;
        return true;
    }

    // Once per frame. paused: a dialog or menu covers the screen (the run waits, then resumes).
    internal PackFlipStep Step(object director, IReadOnlyList<PackFlipCard> cards, float now, bool paused, out int index)
    {
        index = -1;
        Own(director);
        if (director == null || !Landed(cards)) { running = false; return PackFlipStep.Idle; }
        if (!running) return PackFlipStep.Idle;
        if (paused) { if (next < now + StaggerSeconds) next = now + StaggerSeconds; return PackFlipStep.Wait; }
        if (now < next) return PackFlipStep.Wait;
        index = NextCard(cards);
        if (index < 0) { running = false; return PackFlipStep.Idle; }
        if (!attempted.Add(index)) { running = false; stalled = true; index = -1; return PackFlipStep.Idle; }
        next = now + StaggerSeconds;
        return PackFlipStep.Reveal;
    }

    private void Own(object director)
    {
        if (ReferenceEquals(director, owner)) return;
        owner = director; running = false; stalled = false; attempted.Clear();
    }
}

// Pixel bounds are [left, bottom, right, top], in Unity's bottom-left screen coordinates.
internal static class PackFlipBounds
{
    // Reserve room below the card fan, starting near the right edge and stepping left if Back or a card occupies it.
    internal static DeckRect? PhoneSlot(IReadOnlyList<float[]> obstacles, float width, float height)
    {
        // The Phone carousel can put cards beyond the viewport or behind the camera.
        var visible = new List<float[]>();
        foreach (var bounds in obstacles)
            if (Valid(bounds) && bounds[2] > 0 && bounds[3] > 0 && bounds[0] < width && bounds[1] < height)
                visible.Add(bounds);
        for (int step = 0; step < 3; step++)
        {
            var slot = new DeckRect(width * (.78f - step * .16f), height * .045f, width * .16f, height * .07f);
            if (Clear(new[] { slot.X, slot.Y, slot.X + slot.Width, slot.Y + slot.Height }, visible, width, height))
                return slot;
        }
        return null;
    }

    internal static bool Clear(float[] button, IReadOnlyList<float[]> obstacles, float width, float height)
    {
        const float gap = 8f;
        if (!Valid(button) || button[0] < gap || button[1] < gap || button[2] > width - gap || button[3] > height - gap)
            return false;
        foreach (var other in obstacles)
            if (!Valid(other) || (button[0] < other[2] + gap && button[2] > other[0] - gap
                && button[1] < other[3] + gap && button[3] > other[1] - gap)) return false;
        return true;
    }
    private static bool Valid(float[] bounds)
    {
        if (bounds == null || bounds.Length != 4) return false;
        foreach (float value in bounds) if (float.IsNaN(value) || float.IsInfinity(value)) return false;
        return bounds[2] > bounds[0] && bounds[3] > bounds[1];
    }
}

internal struct PackFlipMatrix : IEquatable<PackFlipMatrix>
{
    internal readonly float M00, M01, M02, M03;
    internal readonly float M10, M11, M12, M13;
    internal readonly float M20, M21, M22, M23;
    internal readonly float M30, M31, M32, M33;

    internal PackFlipMatrix(
        float m00, float m01, float m02, float m03,
        float m10, float m11, float m12, float m13,
        float m20, float m21, float m22, float m23,
        float m30, float m31, float m32, float m33)
    {
        M00 = m00; M01 = m01; M02 = m02; M03 = m03;
        M10 = m10; M11 = m11; M12 = m12; M13 = m13;
        M20 = m20; M21 = m21; M22 = m22; M23 = m23;
        M30 = m30; M31 = m31; M32 = m32; M33 = m33;
    }

    public bool Equals(PackFlipMatrix other) =>
        M00 == other.M00 && M01 == other.M01 && M02 == other.M02 && M03 == other.M03
        && M10 == other.M10 && M11 == other.M11 && M12 == other.M12 && M13 == other.M13
        && M20 == other.M20 && M21 == other.M21 && M22 == other.M22 && M23 == other.M23
        && M30 == other.M30 && M31 == other.M31 && M32 == other.M32 && M33 == other.M33;

    public override bool Equals(object obj) => obj is PackFlipMatrix other && Equals(other);
    public override int GetHashCode() => M00.GetHashCode() ^ M11.GetHashCode() ^ M22.GetHashCode() ^ M33.GetHashCode();
}

internal struct PackFlipRect : IEquatable<PackFlipRect>
{
    internal readonly float X, Y, Width, Height;
    internal PackFlipRect(float x, float y, float width, float height) { X = x; Y = y; Width = width; Height = height; }
    public bool Equals(PackFlipRect other) => X == other.X && Y == other.Y && Width == other.Width && Height == other.Height;
    public override bool Equals(object obj) => obj is PackFlipRect other && Equals(other);
    public override int GetHashCode() => X.GetHashCode() ^ Y.GetHashCode() ^ Width.GetHashCode() ^ Height.GetHashCode();
}

internal struct PackFlipProjection : IEquatable<PackFlipProjection>
{
    internal readonly object Camera;
    internal readonly PackFlipMatrix View;
    internal readonly PackFlipMatrix Projection;
    internal readonly PackFlipRect Viewport;

    internal PackFlipProjection(object camera, PackFlipMatrix view, PackFlipMatrix projection, PackFlipRect viewport)
    {
        Camera = camera; View = view; Projection = projection; Viewport = viewport;
    }

    public bool Equals(PackFlipProjection other) =>
        ReferenceEquals(Camera, other.Camera)
        && View.Equals(other.View)
        && Projection.Equals(other.Projection)
        && Viewport.Equals(other.Viewport);

    public override bool Equals(object obj) => obj is PackFlipProjection other && Equals(other);
    public override int GetHashCode() => (Camera?.GetHashCode() ?? 0) ^ View.GetHashCode() ^ Projection.GetHashCode() ^ Viewport.GetHashCode();
}

internal sealed class PackFlipLayoutCache
{
    private readonly List<object> targets = new List<object>();
    private readonly List<PackFlipProjection> projections = new List<PackFlipProjection>();

    internal int Count => targets.Count;

    internal bool MatchesProjections(Func<object, PackFlipProjection> readProjection)
    {
        if (targets.Count == 0 || readProjection == null) return false;
        for (int i = 0; i < targets.Count; i++)
            if (!projections[i].Equals(readProjection(targets[i]))) return false;
        return true;
    }

    internal void RecordProjections(IReadOnlyList<object> observedTargets, Func<object, PackFlipProjection> readProjection)
    {
        targets.Clear();
        projections.Clear();
        if (observedTargets == null || readProjection == null) return;
        for (int i = 0; i < observedTargets.Count; i++)
        {
            object target = observedTargets[i];
            if (target == null) continue;
            bool duplicate = false;
            for (int j = 0; j < targets.Count; j++)
            {
                if (ReferenceEquals(targets[j], target)) { duplicate = true; break; }
            }
            if (duplicate) continue;
            targets.Add(target);
            projections.Add(readProjection(target));
        }
    }

    internal void Clear()
    {
        targets.Clear();
        projections.Clear();
    }
}
