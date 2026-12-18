// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Timing;
using AgOpenWeb.Models.Track;
using TrackModel = AgOpenWeb.Models.Track.Track;

namespace AgOpenWeb.Services.Track;

/// <summary>
/// Auto Track: while AutoSteer is off, the track the tractor drives along, as AgOpenGPS's
/// <c>CTrack.UpdateAutoTrack</c> (the one that replaced <c>FindClosestRefTrack</c>): a heading gate
/// first (every track, a curve by its heading where the tractor is beside it), then the distance to
/// the nearest pass of the track, not to its reference line. The track in use is kept unless another
/// is clearly better (1 m, or a heading that fits it clearly better), held standing still, and when
/// reversing only a clear heading match switches. A switch for a better pass needs 2 m driven with
/// the same track the best.
/// <para>Fork rule: a closed track (the boundary curve, a pivot's circle) is a candidate only on its
/// first two laps, within one and a half pass widths of its first lap. Its laps run all the way into
/// the field, so measured by the nearest lap it fitted everywhere the field's edge runs the tractor's
/// way, and measured by its reference it was nearer than an AB line drawn on the other side: Auto
/// Track brought up the boundary line and never the AB lines and curves (T, field SG120, 17 Dec 2026).
/// A track that is not the one in use pays half its distance to its own first pass (AgOpenGPS), so
/// of two that fit, the one drawn nearer wins; AgOpenGPS's 50 m limit on that distance is left out,
/// since with the boundary curve no longer a candidate mid-field it kept the tractor on no line.</para>
/// <para>Thread: owned by the caller (the view model's host loop): <see cref="Pick"/> reads and writes
/// its few fields on that thread only; nothing else reads them.</para>
/// </summary>
public sealed class AutoTrackPicker
{
    /// <summary>A track whose heading is further than this from the tractor's, either way, is not a candidate.</summary>
    public const double HeadingGateRad = 25.0 * Math.PI / 180.0;
    private const double SnapRad = 20.0 * Math.PI / 180.0;
    private const double SnapReverseRad = 10.0 * Math.PI / 180.0;
    private const double SnapBetterRad = 15.0 * Math.PI / 180.0;
    /// <summary>How much better (m) another track's score must be to take the place of the one in use.</summary>
    public const double MarginM = 1.0;
    /// <summary>How far (m) the tractor drives with the same other track the best before it is taken.</summary>
    public const double ConfirmM = 2.0;
    /// <summary>Under this speed (km/h) the track in use is held.</summary>
    public const double MinSpeedKmh = 1.0;
    private const double PenaltyPerDeg = 0.1;
    private const double EndMarginM = 10.0;
    private const double FirstPassWeight = 0.5;
    /// <summary>A closed track is a candidate within this many pass widths of its first lap's centre.</summary>
    public const double ClosedTrackReachPasses = 1.5;

    /// <summary>How often (s) the search looks for a line while the tractor is not on one (every half second).</summary>
    public const double SearchIntervalS = 0.5;
    /// <summary>How much (m of score) the line last engaged is preferred over the others, until another is engaged or picked.</summary>
    public const double LastEngagedBonusM = 0.5;

    private readonly Func<double> _seconds;
    private TrackModel? _pending;
    private double _travel;
    private Vec2? _lastPos;
    private double _lastSearchS = double.NegativeInfinity;
    private TrackModel? _lastEngaged;
    private TrackModel? _lastSet;

    /// <summary>Clock in seconds; the default is the application's clock (<see cref="Clock"/>).</summary>
    public AutoTrackPicker(Func<double>? seconds = null)
    {
        _seconds = seconds ?? (() => Clock.Current.GetTimestamp() / (double)Clock.Current.Frequency);
    }

    /// <summary>The line last engaged (AutoSteer on), kept until another line is engaged or picked by hand.</summary>
    public TrackModel? LastEngaged => _lastEngaged;

    /// <summary>
    /// Called on every fix with the track in use and whether AutoSteer is on. Engaged: that track is the one
    /// engaged. Not engaged and the track in use is not one the picker set: it was picked by hand, so the
    /// line engaged before is no longer preferred.
    /// </summary>
    public void Sync(TrackModel? selected, bool engaged)
    {
        if (engaged) { _lastEngaged = selected; _lastSet = selected; }
        else if (!ReferenceEquals(selected, _lastSet)) { _lastEngaged = null; _lastSet = selected; }
    }

    /// <summary>
    /// The track to use now: <paramref name="selected"/> or another of <paramref name="tracks"/>.
    /// </summary>
    /// <param name="headingRad">The tractor's heading (radians, 0 north, clockwise).</param>
    /// <param name="widthMinusOverlap">The pass width.</param>
    /// <param name="toolOffset">The tool's offset (m, + right of the tractor).</param>
    /// <param name="nudgeOf">The nudge of a track (m, + right of A→B), the live one for the track in use.</param>
    public TrackModel Pick(IReadOnlyList<TrackModel> tracks, TrackModel selected, Vec2 pivot, double headingRad,
        double speedKmh, bool reverse, double widthMinusOverlap, double toolOffset, Func<TrackModel, double> nudgeOf)
    {
        if (Math.Abs(speedKmh) < MinSpeedKmh) { _lastPos = pivot; ResetPending(); return selected; }

        // The search runs once every SearchIntervalS; between two it keeps the line in use.
        double now = _seconds();
        if (now - _lastSearchS < SearchIntervalS) return selected;
        double step = _lastPos is { } last ? GeometryMath.Distance(last, pivot) : 0;
        _lastPos = pivot;
        _lastSearchS = now;

        var picked = Search(tracks, selected, pivot, headingRad, reverse, widthMinusOverlap, toolOffset, nudgeOf, step);
        if (!ReferenceEquals(picked, selected)) _lastSet = picked;
        return picked;
    }

    private TrackModel Search(IReadOnlyList<TrackModel> tracks, TrackModel selected, Vec2 pivot, double headingRad,
        bool reverse, double widthMinusOverlap, double toolOffset, Func<TrackModel, double> nudgeOf, double step)
    {

        TrackModel? best = null;
        double bestScore = double.MaxValue, bestDiff = Math.PI;
        double curScore = double.MaxValue, curDiff = Math.PI;
        bool curEligible = false;

        for (int i = 0; i < tracks.Count; i++)
        {
            var t = tracks[i];
            bool isSelected = ReferenceEquals(t, selected);
            if (!t.IsVisible || !t.IsGuidanceTrack || t.Points.Count < 2) continue;
            if (!Score(t, pivot, headingRad, isSelected, widthMinusOverlap, toolOffset, nudgeOf(t),
                    out double score, out double diff))
            {
                if (isSelected) curDiff = diff;
                continue;
            }
            if (ReferenceEquals(t, _lastEngaged)) score -= LastEngagedBonusM;
            if (isSelected) { curEligible = true; curScore = score; curDiff = diff; }
            if (score < bestScore) { bestScore = score; best = t; bestDiff = diff; }
        }

        if (best == null || ReferenceEquals(best, selected)) { ResetPending(); return selected; }

        // The heading clearly fits another track better: switch now.
        if (bestDiff <= (reverse ? SnapReverseRad : SnapRad) && curDiff >= bestDiff + SnapBetterRad)
        {
            ResetPending();
            return best;
        }

        if (reverse) { ResetPending(); return selected; }

        if (curEligible && bestScore > curScore - MarginM) { ResetPending(); return selected; }

        // Otherwise switch when it stays the best over a short distance forward.
        if (!ReferenceEquals(best, _pending)) { _pending = best; _travel = 0; }
        _travel += step;
        if (_travel >= ConfirmM)
        {
            ResetPending();
            return best;
        }
        return selected;
    }

    /// <summary>
    /// Set when Auto Track's button turns it on: with no track chosen yet, <see cref="PickFirst"/> is used
    /// once (a field just opened). The caller clears it once a track is in use. Fork only.
    /// </summary>
    public bool FirstPickWanted { get; set; }

    /// <summary>
    /// The visible track that fits the tractor best by <see cref="Score"/>, none in use (so no margin, no
    /// distance driven and no speed asked), or null when none lies the way the tractor faces. Taken, it
    /// clears <see cref="FirstPickWanted"/>.
    /// </summary>
    public TrackModel? PickFirst(IReadOnlyList<TrackModel> tracks, Vec2 pivot, double headingRad,
        double widthMinusOverlap, double toolOffset, Func<TrackModel, double> nudgeOf)
    {
        TrackModel? best = null;
        double bestScore = double.MaxValue;
        for (int i = 0; i < tracks.Count; i++)
        {
            var t = tracks[i];
            if (!t.IsVisible || !t.IsGuidanceTrack || t.Points.Count < 2) continue;
            if (Score(t, pivot, headingRad, false, widthMinusOverlap, toolOffset, nudgeOf(t), out double score, out _)
                && (score -= ReferenceEquals(t, _lastEngaged) ? LastEngagedBonusM : 0) < bestScore)
            {
                bestScore = score;
                best = t;
            }
        }
        ResetPending();
        _lastPos = pivot;
        if (best != null) { FirstPickWanted = false; _lastSet = best; }
        return best;
    }

    /// <summary>Forget a switch on its way (another field, Auto Track switched off).</summary>
    public void ResetPending()
    {
        _pending = null;
        _travel = 0;
    }

    /// <summary>Forget the search's timing and the switch on its way (a field closed or a track set by hand).</summary>
    public void ForgetSearch()
    {
        ResetPending();
        _lastSearchS = double.NegativeInfinity;
    }

    /// <summary>
    /// How well the tractor fits a pass of <paramref name="track"/> (m, lower is better), false
    /// when it is not a candidate: its heading is outside the gate, or a closed track's first two
    /// laps are not where the tractor is. <paramref name="diff"/> is always set.
    /// </summary>
    public static bool Score(TrackModel track, Vec2 pivot, double headingRad, bool isSelected,
        double widthMinusOverlap, double toolOffset, double nudge, out double score, out double diff)
    {
        score = double.MaxValue;
        diff = Math.PI;
        var pts = track.Points;
        double lateral, beyond = 0, trackHeading;

        if (track.IsABLine)
        {
            double dx = pts[1].Easting - pts[0].Easting, dy = pts[1].Northing - pts[0].Northing;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 0.01) return false;
            dx /= len; dy /= len;
            double px = pivot.Easting - pts[0].Easting, py = pivot.Northing - pts[0].Northing;
            lateral = dy * px - dx * py;
            trackHeading = Math.Atan2(dx, dy);
        }
        else
        {
            int n = pts.Count;
            double bestD = double.MaxValue;
            lateral = 0;
            trackHeading = 0;
            bool open = !track.IsClosed;
            for (int j = 0; j < n - 1; j++)
            {
                var a = pts[j];
                var b = pts[j + 1];
                double dx = b.Easting - a.Easting, dy = b.Northing - a.Northing;
                double l2 = dx * dx + dy * dy;
                if (l2 < 1e-6) continue;
                double l = Math.Sqrt(l2);
                double px = pivot.Easting - a.Easting, py = pivot.Northing - a.Northing;
                double tt = (px * dx + py * dy) / l2;
                double ext = EndMarginM / l;
                double tc = Math.Max(open && j == 0 ? -ext : 0, Math.Min(open && j == n - 2 ? 1 + ext : 1, tt));
                double ce = a.Easting + tc * dx - pivot.Easting, cn = a.Northing + tc * dy - pivot.Northing;
                double d = Math.Sqrt(ce * ce + cn * cn);
                if (d < bestD)
                {
                    bestD = d;
                    trackHeading = Math.Atan2(dx, dy);
                    lateral = (dy * px - dx * py) / l;
                    beyond = Math.Sqrt(Math.Max(0, d * d - lateral * lateral));
                }
            }
            if (bestD == double.MaxValue) return false;
        }

        // The angle between the tractor and the track either way (0 to ½π).
        double raw = Math.Abs(Math.IEEERemainder(headingRad - trackHeading, 2 * Math.PI));
        diff = Math.Min(raw, Math.PI - raw);
        if (diff > HeadingGateRad) return false;

        double xte = Math.Abs(lateral), firstPass = Math.Abs(lateral);
        if (widthMinusOverlap > TrackPassPosition.MinWidth)
        {
            double shift = PassGeometry.ToolShift(toolOffset, raw < Math.PI / 2);
            int k = PassGeometry.Nearest(track, lateral, widthMinusOverlap, nudge, shift);
            xte = Math.Abs(lateral - PassGeometry.Offset(track, k, widthMinusOverlap, nudge, shift));
            firstPass = Math.Min(
                Math.Abs(lateral - PassGeometry.Offset(track, 0, widthMinusOverlap, nudge, shift)),
                Math.Abs(lateral - PassGeometry.Offset(track, -1, widthMinusOverlap, nudge, shift)));
            if (track.IsClosed && firstPass > ClosedTrackReachPasses * widthMinusOverlap) return false;
        }

        score = Math.Sqrt(xte * xte + beyond * beyond) + PenaltyPerDeg * diff * 180.0 / Math.PI;
        if (!isSelected) score += FirstPassWeight * Math.Sqrt(firstPass * firstPass + beyond * beyond);
        return true;
    }
}
