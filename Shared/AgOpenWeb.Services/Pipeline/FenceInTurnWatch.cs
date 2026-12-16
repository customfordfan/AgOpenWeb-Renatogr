// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;

namespace AgOpenWeb.Services.Pipeline;

/// <summary>
/// The hard fence while a U-turn is driven with AutoSteer on (fork only). The fence guard
/// (<see cref="HardFenceGuard.HeadingOut"/>) is off in a turn, as the turn was planned to keep the implement the
/// U-turn distance inside; a turn driven wide of its path had nothing to stop it (the beta robot on Tapada da Casa,
/// the night of 15 Dec 2026: an 8 m front boom 2.3 m over the fence inside a planner turn). The first
/// <see cref="Look"/> of a turn keeps how far each point of the implement is over the fence
/// (<see cref="HardFenceGuard.OverEach"/>: 0 for a point inside); a later look that finds a point more than
/// <see cref="HardFenceGuard.Margin"/> further over than it was then says <see cref="Verdict.FurtherOver"/>, and one
/// that can't measure (a fence corner, a place or a heading that is no number, a fence of more corners than one look
/// measures, <see cref="HardFenceGuard.MostEdgesPerLook"/>) says <see cref="Verdict.Unread"/>.
/// Each point is held to its own start, so a turn started with one end over (a manual turn on a pass along the fence)
/// may go on as long as no point goes further out, and an end that was inside may not cross by more than the margin.
/// The margin is the fence guard's own: a measured place moves a few centimetres from fix to fix, and a turn that
/// starts with the implement at the fence must not be stopped by that.
/// The start is measured afresh when the fence changes: another outline than the one the start was measured on, unless
/// it has as many corners and each is within <see cref="OutlineTolerance"/> (1 cm) of that one's, compared corner by
/// corner (no point's distance to the fence then moves by more than that, a fiftieth of the margin). The outline's
/// stamp (<see cref="BoundaryPolygon.OutlineStamp"/>) tells only whether to compare: it rounds each coordinate to the
/// centimetre, so a corner moved a millimetre across a rounding step changed it and measured the start afresh, from
/// wherever the turn had taken the implement by then; and edits that add up past the centimetre are held to the
/// start's outline, never to the last one (Sourcery on fork #686). It is measured afresh too when the
/// implement's width changes, when AutoSteer has come on again (the pipeline's count of the times it came on, so a
/// switch off by another guard of the cycle and on again before the next cycle counts too), and after
/// <see cref="Forget"/> (no turn driven, no hard fence). It is measured afresh too when the stamp of the settings the
/// place was worked out with changes (the pipeline's <c>rig</c>: the stamp the 100 Hz control loop published with the
/// place, <see cref="Interfaces.ToolPose.Rig"/>, with the offset the pipeline adds; Sourcery on fork #686: a tool offset
/// changed in a turn moved every point at once, and that move was taken as the turn's), so a change is measured from
/// the first place worked out with it, however late that comes. A fence replaced while a look measures it (its stamp
/// not the same after the measure as before), or one that can't be measured and was replaced since its stamp was read,
/// gives nothing from that look, and the next look measures a new start or says it can't: what was looked at may be of
/// two outlines (Sourcery on fork #686; the app replaces an outline's points, or the whole outline, and never moves the
/// points of the one in use). A width that is no number, under 0 or wider than any
/// implement the settings take (<see cref="MostReach"/>) is <see cref="Verdict.Unread"/>: looked at only at its
/// centre, or at millions of points, it would pass or stall the cycle (Sourcery on fork #686). Thread: owned by the GPS cycle's thread (GpsPipelineService runs every look and every forget
/// there); nothing else reads or writes it, so it takes no lock. Its arrays (the points' start and now, and
/// <see cref="HardFenceGuard.OverEach"/>'s room, <see cref="HardFenceGuard.OverScratch"/>, which holds no more than
/// <see cref="HardFenceGuard.MostScratchEdges"/> corners) are made again only when the implement needs more points, or
/// the fence has more corners, than they hold: nothing is allocated per cycle, and nothing in proportion to a fence of
/// millions of corners. The start's outline is not copied: the watch keeps the outline's list itself (the app puts a
/// new list in place of an outline's, and never moves the points of the one in use) with a hash of every corner's
/// exact place taken then, so a list changed in place since is never compared as the start's (Sourcery on fork #686).
/// </summary>
public sealed class FenceInTurnWatch
{
    /// <summary>Half the widest implement the settings take (<see cref="HardFenceGuard.MostReach"/>): a reach past it
    /// is no implement, and at a point every <see cref="HardFenceGuard.ObstacleStep"/> it is 12 801 points at most.</summary>
    public const double MostReach = HardFenceGuard.MostReach;

    /// <summary>How far each corner of a fence replaced in a turn may be from the same corner of the outline the start
    /// was measured on for the start to be kept (metres): a fiftieth of <see cref="HardFenceGuard.Margin"/>.</summary>
    public const double OutlineTolerance = 0.01;

    public enum Verdict
    {
        /// <summary>Nothing to say: the start kept, or no point further over than it allows.</summary>
        Fine,

        /// <summary>A point of the implement more than <see cref="HardFenceGuard.Margin"/> further over the fence
        /// than it was when the turn started.</summary>
        FurtherOver,

        /// <summary>How far the implement is over can't be measured: a fence corner, a place or a heading that is no
        /// number, or a fence of more corners than one look measures (<see cref="HardFenceGuard.MostEdgesPerLook"/>).</summary>
        Unread,
    }

    private double[] _start = Array.Empty<double>();
    private double[] _now = Array.Empty<double>();
    private readonly HardFenceGuard.OverScratch _scratch = new();
    private int _points; // 0 = no start kept
    private long _fenceStamp;
    // The outline the start was measured on (its list, with a hash of every corner's exact place taken then), and the
    // stamp of a later outline found within OutlineTolerance of it (so it is compared once, not at every look).
    private List<BoundaryPoint>? _outline;
    private ulong _outlineHash;
    private long _closeStamp;
    private bool _closeKnown;
    private double _reach;
    private long _engagement;
    private int _rig;

    /// <summary>For the tests: runs between a look's first read of the fence's stamp and its check that the fence can
    /// be measured, where a fence replaced just before that check shows.</summary>
    internal Action? BeforeCheck { get; set; }

    /// <summary>For the tests: runs between a look's first read of the fence's stamp and its measure, where a fence
    /// replaced just before it is measured shows.</summary>
    internal Action? BeforeMeasure { get; set; }

    /// <summary>For the tests: runs between a look's measure and its second read of the fence's stamp, where a fence
    /// replaced while it is measured shows.</summary>
    internal Action? AfterMeasure { get; set; }

    /// <summary>Whether a turn's start is kept (a turn being watched).</summary>
    public bool Watching => _points > 0;

    /// <summary>After <see cref="Verdict.FurtherOver"/>: how far the point that went furthest is over now, and how far
    /// it was when the turn started (metres).</summary>
    public double OverNow { get; private set; }

    /// <inheritdoc cref="OverNow"/>
    public double OverAtStart { get; private set; }

    /// <summary>No turn watched any more: the next <see cref="Look"/> keeps a new start.</summary>
    public void Forget() => _points = 0;

    /// <summary>
    /// One look, in a cycle with a U-turn driven forward with AutoSteer on and <paramref name="fence"/> the hard outer
    /// boundary: the implement is the line <paramref name="reach"/> either side of <paramref name="toolCentre"/>,
    /// across <paramref name="toolHeading"/> (radians). <paramref name="engagement"/> is how many times AutoSteer has
    /// come on (<c>GpsPipelineService</c> counts them): another number than the start's is a turn AutoSteer came on
    /// again in, measured from then. <paramref name="rig"/> is a stamp of the settings <paramref name="toolCentre"/> was
    /// worked out with (<see cref="Interfaces.ToolPose.Rig"/> and the offset added to it): another one measures the
    /// start afresh. A <see cref="Verdict.FurtherOver"/> or <see cref="Verdict.Unread"/> forgets the start: AutoSteer
    /// goes off with it.
    /// </summary>
    public Verdict Look(BoundaryPolygon fence, Vec3 toolCentre, double toolHeading, double reach, long engagement,
        int rig = 0)
    {
        if (!double.IsFinite(toolHeading) || !double.IsFinite(toolCentre.Easting) || !double.IsFinite(toolCentre.Northing)
            || !(reach >= 0 && reach <= MostReach))
        {
            Forget();
            return Verdict.Unread;
        }

        long stamp = fence.OutlineStamp;
        BeforeCheck?.Invoke();
        if (!fence.IsFinite)
        {
            // Can't be measured, unless it was replaced since its stamp was read: then that may be another outline's
            // answer, and the next look reads the new one (Sourcery on fork #686).
            Forget();
            return fence.OutlineStamp == stamp ? Verdict.Unread : Verdict.Fine;
        }

        int points = HardFenceGuard.PointsAcross(reach);
        if (_now.Length < points) _now = new double[points];
        var now = _now.AsSpan(0, points);
        BeforeMeasure?.Invoke();
        HardFenceGuard.OverEach(fence, toolCentre, toolHeading, reach, now, _scratch);
        // Whether the start is kept, and the outline a new start is measured on, are read before the fence's stamp is
        // read again, so both are of the outline measured: one replaced after that read is the next look's.
        bool keep = _points == points && _reach == reach && _engagement == engagement && _rig == rig
            && (stamp == _fenceStamp || (_closeKnown && stamp == _closeStamp) || CloseToStartOutline(fence.Points));
        if (!keep) KeepOutline(fence.Points);
        AfterMeasure?.Invoke();
        if (fence.OutlineStamp != stamp)
        {
            Forget();
            return Verdict.Fine;
        }
        foreach (double over in now)
            if (!double.IsFinite(over))
            {
                Forget();
                return Verdict.Unread;
            }

        if (!keep)
        {
            if (_start.Length < points) _start = new double[points];
            now.CopyTo(_start);
            _points = points;
            _fenceStamp = stamp;
            _closeKnown = false;
            _reach = reach;
            _engagement = engagement;
            _rig = rig;
            return Verdict.Fine;
        }
        if (stamp != _fenceStamp)
        {
            _closeStamp = stamp;
            _closeKnown = true;
        }

        int worst = -1;
        double worstGain = HardFenceGuard.Margin;
        for (int i = 0; i < points; i++)
        {
            double gain = now[i] - _start[i];
            if (gain > worstGain)
            {
                worstGain = gain;
                worst = i;
            }
        }
        if (worst < 0) return Verdict.Fine;

        OverNow = now[worst];
        OverAtStart = _start[worst];
        Forget();
        return Verdict.FurtherOver;
    }

    // Whether the outline has as many corners as the one the start was measured on, each within OutlineTolerance of
    // the same corner there. That list changed in place since the start (its hash not the one taken then) is not the
    // start's outline any more, and nothing is compared with it.
    private bool CloseToStartOutline(List<BoundaryPoint> corners)
    {
        var start = _outline;
        if (start is null || corners.Count != start.Count || HashOf(start) != _outlineHash) return false;
        for (int i = 0; i < corners.Count; i++)
        {
            double dE = corners[i].Easting - start[i].Easting, dN = corners[i].Northing - start[i].Northing;
            if (!(dE * dE + dN * dN <= OutlineTolerance * OutlineTolerance)) return false;
        }
        return true;
    }

    private void KeepOutline(List<BoundaryPoint> corners)
    {
        _outline = corners;
        _outlineHash = HashOf(corners);
    }

    // Every corner's exact place (its bits, not rounded) and how many there are, mixed (splitmix64's finaliser).
    internal static ulong HashOf(List<BoundaryPoint> corners)
    {
        ulong h = Mix(0x9E3779B97F4A7C15UL ^ (ulong)corners.Count);
        for (int i = 0; i < corners.Count; i++)
        {
            h = Mix(h ^ (ulong)BitConverter.DoubleToInt64Bits(corners[i].Easting));
            h = Mix(h ^ (ulong)BitConverter.DoubleToInt64Bits(corners[i].Northing));
        }
        return h;
    }

    private static ulong Mix(ulong z)
    {
        z += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
