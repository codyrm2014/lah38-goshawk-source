using System;

namespace LAH38.Goshawk
{
    /// <summary>
    /// *** THE SIDEWAYS `SystemStatus` LEGENDS - THE ARITHMETIC, PURE. ***
    ///
    /// Imports `System` and nothing else, so it can be linked into a
    /// standalone unit test and execute every rule on a plain .NET runtime with
    /// no Unity and no game installed. There is exactly one copy of the angle
    /// arithmetic in the repository and the fixture compiles the same bytes the
    /// plugin ships.
    ///
    /// ⚠⚠ WHY THIS IS NO LONGER A BLIND OVERRIDE OF VANILLA, WHICH IS THE ONLY
    /// REASON IT SHIPS. The previous pass HELD THIS FIX because we could not
    /// tell whether vanilla's rotation was a defect or a deliberate choice, and
    /// zeroing a value you do not understand is how a mod breaks something that
    /// worked. The discriminator arrived from the owner's own footage
    /// (`gauge check chicane.mp4`), read frame by frame:
    ///
    ///   **The Chicane presents that legend row on a NARROW VERTICAL SIDE
    ///   PANEL** - stacked top to bottom, reading left to right normally,
    ///   `ENGINE / FLIGHT CONTROL / OPTICAL / GEAR / MODE: NAV / FUEL`,
    ///   numbered 1-6 down one side and A-F down the other.
    ///
    /// ⇒ **VANILLA IS NOT WRONG. A quarter turn is CORRECT for a vertical
    /// panel.** What differs is OUR PLACEMENT: we instantiate the same canvas
    /// and present the row along the BOTTOM EDGE of a HORIZONTAL screen, where
    /// the same quarter turn renders it sideways. The rotation is right for the
    /// geometry it was authored against and wrong for ours, so correcting it on
    /// OUR instantiated canvas - and only ours - is a placement fix, not an
    /// opinion about the base game.
    ///
    /// ⚠ AND THE CORRECTION IS MEASURED, NOT ASSUMED. Nothing here contains a
    /// literal 90. The composed rotation from the canvas root down to each
    /// legend label is READ off the live transforms and whatever it turns out
    /// to be is cancelled, so the fix holds if vanilla ships +90, -90, or
    /// something else again after a patch - and it does NOTHING if the row is
    /// already upright, which is what keeps it safe on a canvas we have not
    /// seen.
    ///
    /// ⚠⚠ WHAT THIS MUST NOT TOUCH, and both halves were established last
    /// pass: it is a **UI RectTransform inside the canvas**, NOT the screen's
    /// face frame. It therefore cannot interact with vango's 9.24 deg face
    /// roll and **cannot tip the camera image** - the canvas renders into a
    /// RenderTexture and the face frame is the geometry that SAMPLES that
    /// texture, so the face frame is not an ancestor of anything in this chain.
    /// `WalkIsInsideCanvas` is the guard that keeps it that way, and the
    /// fixture asserts the walk terminates AT the canvas root rather than
    /// climbing past it.
    /// </summary>
    internal static class SystemStatusLegendRules
    {
        /// <summary>
        /// How far from horizontal a legend row may sit and still be called
        /// upright. 1 degree: tight enough that a quarter turn cannot pass,
        /// loose enough to survive Euler round-tripping through
        /// `localEulerAngles`, which is lossy.
        ///
        /// ⚠ NOT a tuning constant for appearance - it is a measurement
        /// tolerance on an angle that should be exactly zero.
        /// </summary>
        internal const float UprightToleranceDeg = 1.0f;

        /// <summary>
        /// Unity's `localEulerAngles` reports 0..360. Normalise to (-180, 180]
        /// so that 359.5 reads as -0.5 and is upright, rather than as a
        /// near-full turn.
        ///
        /// ⚠ THIS IS THE SIGN TRAP. Without it a tiny negative authored
        /// rotation presents as ~360 and the "is it upright" test fails on a
        /// canvas that was already correct, which would make the fix fire on
        /// vanilla helicopters' geometry if the scoping ever slipped.
        /// </summary>
        internal static float NormalizeDeg(float deg)
        {
            if (float.IsNaN(deg) || float.IsInfinity(deg)) return 0f;
            double d = deg % 360.0;
            if (d > 180.0) d -= 360.0;
            if (d <= -180.0) d += 360.0;
            return (float)d;
        }

        /// <summary>
        /// The composed Z rotation of a transform chain, in degrees, normalised.
        /// `chain` is ordered leaf-first or root-first - addition commutes, so
        /// the order does not matter, which is deliberate: an ordering bug here
        /// would be invisible.
        /// </summary>
        internal static float ComposeZ(float[] localZDegrees)
        {
            if (localZDegrees == null) return 0f;
            double sum = 0.0;
            for (int i = 0; i < localZDegrees.Length; i++)
            {
                float z = localZDegrees[i];
                if (float.IsNaN(z) || float.IsInfinity(z)) continue;
                sum += NormalizeDeg(z);
            }
            return NormalizeDeg((float)sum);
        }

        /// <summary>Is a composed rotation upright, i.e. does the row read
        /// horizontally?</summary>
        internal static bool IsUpright(float composedZDeg)
            => Math.Abs(NormalizeDeg(composedZDeg)) <= UprightToleranceDeg;

        /// <summary>
        /// The local Z to subtract to make a composed chain upright. Zero when
        /// the chain is already upright, so a canvas that does not have the
        /// defect is not written to at all.
        ///
        /// ⚠ A fix that writes unconditionally cannot be distinguished from a
        /// fix that is not needed, and this project has shipped "the write
        /// happened" as evidence before.
        /// </summary>
        internal static float CorrectionFor(float composedZDeg)
            => IsUpright(composedZDeg) ? 0f : NormalizeDeg(composedZDeg);

        /// <summary>
        /// *** THE CONSEQUENCE PREDICATE, AND IT IS DELIBERATELY NOT "A
        /// ROTATION WAS ZEROED". ***
        ///
        /// The owner's requirement is that the legends READ UPRIGHT ON OUR
        /// BOTTOM-EDGE PRESENTATION. Three independently falsifiable terms,
        /// every one of them measured AFTER the write:
        ///
        ///   1. `labelsFound > 0` - a fix applied to nothing is not a fix, and
        ///      a canvas whose legend labels we failed to resolve must not
        ///      report success. This is the term that catches the whole feature
        ///      silently finding zero objects, which is this repository's most
        ///      expensive recurring defect.
        ///   2. `labelsUpright == labelsFound` - EVERY label, not the container
        ///      we happened to touch. A child carrying its own quarter turn
        ///      would leave the row sideways while the container measured
        ///      upright, and only a per-label re-measurement can see that.
        ///   3. `!faceFrameTouched` - the fix stayed inside the canvas. If it
        ///      ever climbed to the screen's face frame it could tip the camera
        ///      image, which is a defect strictly worse than the one being
        ///      fixed, so it is part of the consequence rather than a comment.
        /// </summary>
        internal static bool Consequence(int labelsFound, int labelsUpright,
                                         bool faceFrameTouched)
        {
            if (faceFrameTouched) return false;
            if (labelsFound <= 0) return false;
            return labelsUpright == labelsFound;
        }

        /// <summary>
        /// Is a walk of `steps` from the legend transform still inside the
        /// canvas? The walk must terminate AT the canvas root; reaching it is
        /// success, passing it is the failure this guards.
        /// </summary>
        internal static bool WalkIsInsideCanvas(bool reachedCanvasRoot, bool wentPastRoot)
            => reachedCanvasRoot && !wentPastRoot;
    }
}
