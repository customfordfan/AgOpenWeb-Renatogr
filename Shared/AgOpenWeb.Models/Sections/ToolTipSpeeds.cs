// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using AgOpenWeb.Models.Base;

namespace AgOpenWeb.Models.Sections;

/// <summary>
/// How fast the implement's two tips go: the left edge of section 1 and the right edge of the last section. PGN 229
/// carries them in bytes 13 and 14 (Lspeed, Rspeed) for a rate controller's or a planter drive's turn compensation: in
/// a bend the outer tip goes faster than the tractor and the inner one slower. The rule is AgOpenGPS's
/// (<c>Position.designer.cs</c>, <c>CalculateSectionLookAhead</c>: <c>tool.farLeftSpeed</c>, <c>farRightSpeed</c>):
/// each tip's way since the last sample over the time it took, in m/s, at most <see cref="MaxTimesVehicle"/> times the
/// tractor's speed (its <c>meterPerSecPerPixel</c>), a tip going backwards (against the implement's heading, or the
/// tractor reversing) or slower than <see cref="MinMps"/> counted as <see cref="MinMps"/>, and each sample taken in at
/// <see cref="NewShare"/> of the speed (the rest the speed before). AgOpenGPS samples once a fix; here the 100 Hz
/// control tick asks every tick and a sample is taken each <see cref="SampleSeconds"/> of the motion clock, as AgOpenGPS
/// at 10 Hz. A gap of more than <see cref="MaxGapSeconds"/> (no pose, the clock set back) starts again from where the
/// tips are, so the way across it is never read as speed. Fork only: official AgOpenWeb sends the tractor's speed in
/// km/h × 10 in both bytes.
///
/// <para><b>Thread:</b> the control tick's (<c>ControlTick</c>), which owns it and runs one tick at a time;
/// <see cref="LeftMps"/> and <see cref="RightMps"/> are read on that tick and handed to AutoSteer's state.</para>
/// </summary>
public sealed class ToolTipSpeeds
{
    /// <summary>Seconds of the motion clock between two samples (AgOpenGPS samples once a fix, at 10 Hz).</summary>
    public const double SampleSeconds = 0.1;

    /// <summary>A longer time since the last sample is a gap: start again from where the tips are.</summary>
    public const double MaxGapSeconds = 1.0;

    /// <summary>The least speed told, m/s: a tip standing, slower or going backwards is told this (AgOpenGPS).</summary>
    public const double MinMps = 0.1;

    /// <summary>A tip is told at most this many times the tractor's speed (AgOpenGPS: the tractor's km/h × 4.5 in
    /// tenths of m/s), so a jump of the pose is never read as a fast tip.</summary>
    public const double MaxTimesVehicle = 1.62;

    /// <summary>The share of each new sample in the speed told (AgOpenGPS: 0.3, the speed before 0.7).</summary>
    public const double NewShare = 0.3;

    private bool _started;
    private double _lastSeconds;
    private Vec2 _lastLeft;
    private Vec2 _lastRight;

    /// <summary>The left tip's speed, m/s (0 before the first sample).</summary>
    public double LeftMps { get; private set; }

    /// <summary>The right tip's speed, m/s (0 before the first sample).</summary>
    public double RightMps { get; private set; }

    /// <summary>
    /// One look at the tips, at <paramref name="seconds"/> on the motion clock. A sample is taken once
    /// <see cref="SampleSeconds"/> have passed since the last one; nothing changes before that.
    /// </summary>
    /// <param name="leftTip">The left edge of section 1, on the field's plane.</param>
    /// <param name="rightTip">The right edge of the last section.</param>
    /// <param name="toolHeading">The implement's heading, radians (0 north, clockwise).</param>
    /// <param name="vehicleSpeedMps">The tractor's speed, m/s.</param>
    /// <param name="reversing">The tractor reversing: both tips go backwards.</param>
    /// <param name="seconds">Now, seconds on the motion clock.</param>
    public void Sample(Vec2 leftTip, Vec2 rightTip, double toolHeading, double vehicleSpeedMps, bool reversing,
        double seconds)
    {
        if (!IsFinite(leftTip) || !IsFinite(rightTip) || !double.IsFinite(toolHeading)
            || !double.IsFinite(vehicleSpeedMps) || !double.IsFinite(seconds))
        {
            _started = false;
            return;
        }
        double dt = seconds - _lastSeconds;
        if (!_started || dt < 0 || dt > MaxGapSeconds)
        {
            Begin(leftTip, rightTip, seconds);
            return;
        }
        if (dt < SampleSeconds) return;

        double max = MaxTimesVehicle * Math.Abs(vehicleSpeedMps);
        LeftMps = Smooth(LeftMps, TipMps(_lastLeft, leftTip, toolHeading, dt, max, reversing));
        RightMps = Smooth(RightMps, TipMps(_lastRight, rightTip, toolHeading, dt, max, reversing));
        Begin(leftTip, rightTip, seconds);
    }

    /// <summary>Forget the speeds and the last sample: 0 told until the next samples.</summary>
    public void Reset()
    {
        _started = false;
        LeftMps = 0;
        RightMps = 0;
    }

    private void Begin(Vec2 leftTip, Vec2 rightTip, double seconds)
    {
        _lastLeft = leftTip;
        _lastRight = rightTip;
        _lastSeconds = seconds;
        _started = true;
    }

    // One tip's speed over a sample: its way over the time, held to the most a tip goes, told as MinMps when it goes
    // backwards or slower (AgOpenGPS: the speed made negative, then raised to 0.1).
    private static double TipMps(Vec2 from, Vec2 to, double heading, double dt, double max, bool reversing)
    {
        double de = to.Easting - from.Easting;
        double dn = to.Northing - from.Northing;
        double mps = Math.Sqrt(de * de + dn * dn) / dt;
        if (mps > max) mps = max;
        bool backwards = reversing || de * Math.Sin(heading) + dn * Math.Cos(heading) < 0;
        if (backwards) return MinMps;
        return mps < MinMps ? MinMps : mps;
    }

    private static double Smooth(double before, double sample) => before * (1 - NewShare) + sample * NewShare;

    private static bool IsFinite(Vec2 p) => double.IsFinite(p.Easting) && double.IsFinite(p.Northing);
}
