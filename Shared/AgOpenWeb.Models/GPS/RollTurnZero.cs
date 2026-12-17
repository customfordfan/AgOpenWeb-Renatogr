// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;

namespace AgOpenWeb.Models.GPS;

/// <summary>Where a roll zero by turning round is (<see cref="RollTurnZero"/>).</summary>
public enum RollTurnStep : byte
{
    /// <summary>Nothing measured.</summary>
    Idle = 0,
    /// <summary>The roll of the first way being measured.</summary>
    FirstWay = 1,
    /// <summary>The first way measured: waiting for the implement or tractor turned round on the same spot.</summary>
    TurnRound = 2,
    /// <summary>The roll of the second way being measured.</summary>
    SecondWay = 3,
}

/// <summary>What a step of <see cref="RollTurnZero"/> came to.</summary>
public enum RollTurnEnd
{
    /// <summary>The first way measured: turn round and measure the second.</summary>
    FirstWayDone,
    /// <summary>Both ways measured: the zero is their mean.</summary>
    Kept,
    /// <summary>A measure that cannot be used (<see cref="RollTurnNews.Why"/>): the first way's is measured again from
    /// the start, the second way's from the turn round, the first way kept; but a zero over
    /// <see cref="RollTurnZero.MaxZeroDeg"/> (<see cref="RollTurnZero.ZeroTooBig"/>) ends the run, the
    /// first way dropped: it starts again from the first way (the board's mounting is checked first).</summary>
    Refused,
    /// <summary>The operator stopped it.</summary>
    Cancelled,
    /// <summary>The second way was not measured within <see cref="RollTurnZero.WaitMs"/>.</summary>
    Expired,
}

/// <summary>What the rule takes of one fix (<see cref="RollTurnZero"/>): the implement's GPS
/// (<see cref="ImplementGpsFix"/>, converted where it is passed) or the tractor's (<c>TractorRollTurnZeroService</c>).</summary>
/// <param name="Latitude">The antenna's place.</param>
/// <param name="FixQuality">The GGA quality: 4 RTK fixed.</param>
/// <param name="SpeedKmh">Speed over ground, km/h; NaN with none.</param>
/// <param name="Heading">The vehicle's heading from the antennas, degrees (an implement's board sends it so; the tractor's
/// is the receiver's with the dual heading offset added, as the heading fusion adds it).</param>
/// <param name="HasDualHeading">The heading is the antennas' (a dual receiver), not an IMU's or none.</param>
/// <param name="Roll">The roll as the board sends it (no invert, no zero), degrees; NaN when the fix carries none.</param>
public readonly record struct RollTurnFix(double Latitude, double Longitude, int FixQuality, double SpeedKmh,
    double Heading, bool HasDualHeading, double Roll)
{
    private const double KnotsToKmh = 1.852;

    /// <summary>The implement's fix: its speed is in knots. Implicit, so the implement's GPS passes its own fixes.</summary>
    public static implicit operator RollTurnFix(in ImplementGpsFix f) =>
        new(f.Latitude, f.Longitude, f.FixQuality, f.SpeedKnots * KnotsToKmh, f.Heading, f.HasDualHeading, f.Roll);
}

/// <summary>What one way measured: the roll as the board sends it (no invert, no zero), averaged.</summary>
/// <param name="RollDeg">The mean roll, degrees, as sent.</param>
/// <param name="SdDeg">Its standard deviation over the measure.</param>
/// <param name="Count">The fixes taken.</param>
/// <param name="HeadingDeg">The receiver's own heading (the antennas'), their circular mean; NaN with none.</param>
/// <param name="Latitude">The antenna's mean place.</param>
public readonly record struct RollTurnWay(double RollDeg, double SdDeg, int Count, double HeadingDeg, double Latitude,
    double Longitude);

/// <summary>What happened, for the operator, the log and the calibration history.</summary>
/// <param name="Why">A refusal's short name (<see cref="RollTurnZero"/>'s constants); null otherwise.</param>
/// <param name="First">The first way, when it was measured.</param>
/// <param name="Second">The second way, when it was measured.</param>
/// <param name="Partial">What a refused or stopped measure had taken by then.</param>
/// <param name="ZeroDeg">The zero, in the units the setting keeps (after <i>Invert roll</i>); NaN until both ways.</param>
/// <param name="GroundDeg">The ground's roll on the spot, as the first way saw it (+ right side down); NaN until both.</param>
/// <param name="TurnDeg">How far the implement was turned between the two ways (0 to 180); NaN until both ways are in.</param>
/// <param name="ApartAcrossM">How far the point compared of the second way is from the first's, across the first way
/// (+ right): an implement's centre line, a tractor's rear axle; NaN until both ways are in.</param>
/// <param name="ApartAlongM">How far that point moved along the first way (+ ahead): on an implement the centre line's point at
/// the antenna, which moves twice the antenna's distance ahead of the wheels when they stand on the same spots; NaN until both
/// ways are in.</param>
public sealed record RollTurnNews(RollTurnEnd End, string? Why, RollTurnWay? First, RollTurnWay? Second,
    RollTurnWay? Partial, double ZeroDeg, double GroundDeg, double TurnDeg, double ApartAcrossM, double ApartAlongM);

/// <summary>What the card shows live of the last fix (<see cref="RollTurnZero.Checks"/>).</summary>
[Flags]
public enum RollTurnChecks : byte
{
    None = 0,
    /// <summary>A fix in the last 2 s.</summary>
    Heard = 1,
    /// <summary>RTK fixed.</summary>
    RtkFixed = 2,
    /// <summary>With the antennas' heading.</summary>
    DualHeading = 4,
    /// <summary>Standing still: under <see cref="RollTurnZero.MaxSpeedKmh"/> and, while a way is measured, within
    /// <see cref="RollTurnZero.MaxHeadingSpreadDeg"/> of its first fix's heading (both refuse it as
    /// <see cref="RollTurnZero.Moved"/>).</summary>
    Still = 8,
    /// <summary>Turned round from the first way within the tolerance.</summary>
    TurnedRound = 16,
    /// <summary>On the first way's spot.</summary>
    SameSpot = 32,
    /// <summary>Its roll read (a number in the sentence): a fix without it is refused as
    /// <see cref="RollTurnZero.NoRoll"/>, RTK fixed or not.</summary>
    RollRead = 64,
}

/// <summary>Where the implement or tractor stands now against its first way, for the card while it is turned round
/// (<see cref="RollTurnZero.Live"/>): the same sums the end makes with the second way's means.</summary>
/// <param name="TurnDeg">How far it is turned from the first way's heading (0 to 180).</param>
/// <param name="OffRoundDeg">How far its heading is from the first way's turned round exactly (-180 to 180, + clockwise:
/// pointing right of it): what the card's bar shows.</param>
/// <param name="AcrossM">The point compared (an implement's centre line, a tractor's rear axle) from the first way's, across
/// the first way (+ right).</param>
/// <param name="AlongM">That point from the first way's, along it (+ ahead).</param>
public readonly record struct RollTurnLive(double TurnDeg, double OffRoundDeg, double AcrossM, double AlongM)
{
    /// <summary>How far along is still the same spot (<see cref="RollTurnZero.MaxAlongM"/>, the rule's own).</summary>
    public double MaxAlongM { get; init; } = RollTurnZero.MaxApartAlongM;
    /// <summary>Turned round within <see cref="RollTurnZero.TurnToleranceDeg"/>.</summary>
    public bool TurnedRound => Math.Abs(TurnDeg - 180) <= RollTurnZero.TurnToleranceDeg;
    /// <summary>On the first way's spot: within <see cref="RollTurnZero.MaxApartAcrossM"/> across and
    /// <see cref="MaxAlongM"/> along.</summary>
    public bool SameSpot => Math.Abs(AcrossM) <= RollTurnZero.MaxApartAcrossM && Math.Abs(AlongM) <= MaxAlongM;
}

/// <summary>
/// A roll zero with no level ground (fork only), for a trailed implement's GPS (<c>ImplementGpsService</c>) and for the
/// tractor's (<c>TractorRollTurnZeroService</c>, the steer wizard's Roll step). First a tester's seed drill, 8 Dec 2026: no
/// level place long enough for the tractor and the drill; then his tractor, whose yard looks level and is not. The drill rolls on its own (a horizontal pin at the tractor's arms), so only the
/// spots its own wheels stand on matter: its roll is measured standing still one way, then with the drill turned round
/// and its wheels on the same spots. The ground's roll is seen with one sign each way and the board's mounting error
/// with the same sign both ways, so the mean of the two readings is the mounting error (the zero) and half their
/// difference is the ground's roll. Each way is the mean of <see cref="MeasureMs"/> of fixes, all RTK fixed and
/// standing still (the drill's roll on a dual receiver reads 0 without RTK fixed, and wanders by a few hundredths of a
/// degree between fixes). A tractor's front axle swings on its pin, so on a tractor it is the rear wheels that stand on the
/// same spots, swapped: the point compared is the rear axle's middle, the antenna less its place ahead of the axle and right
/// of the centre (<c>antennaAheadM</c>, <c>antennaRightM</c>; an implement gives only the second), within
/// <see cref="TractorMaxApartAlongM"/> along. Pure: the service gives it every fix heard and looks at it on its timer.
/// </summary>
public sealed class RollTurnZero
{
    /// <summary>How long each way is measured (by the fixes' arrival).</summary>
    public const long MeasureMs = 10_000;
    /// <summary>Fewer fixes than this in a way (the board sending slowly) is no measure.</summary>
    public const int MinFixes = 50;
    /// <summary>Faster than this (km/h) at any fix, the implement is not standing still.</summary>
    public const double MaxSpeedKmh = 0.5;
    /// <summary>A heading further than this (degrees) from the way's first is the implement turning.</summary>
    public const double MaxHeadingSpreadDeg = 5.0;
    /// <summary>A roll wandering more than this (standard deviation, degrees) over a way is no measure.</summary>
    public const double MaxSdDeg = 0.3;
    /// <summary>The second way's heading must be within this of the first's turned round (degrees). Off round by an angle,
    /// the ground's slope along the way leaks into the zero by half its sine: at 5° a slope of 5° along it leaves 0.22°;
    /// at the 20° allowed first, 0.86° (Sourcery on fork #651). The wheels on their two marks, 2 m apart, give the turn
    /// within a few degrees.</summary>
    public const double TurnToleranceDeg = 5.0;
    /// <summary>The point compared of the second way (an implement's centre line, a tractor's rear axle) further across
    /// than this from the first's (metres) is not the same spot.</summary>
    public const double MaxApartAcrossM = 0.5;
    /// <summary>On an implement, the antenna's spot further along than this (metres) is not the same spot: an antenna ahead
    /// of or behind the wheels moves twice that distance when the implement turns round about them.</summary>
    public const double MaxApartAlongM = 5.0;
    /// <summary>On a tractor, its rear axle's middle further along than this (metres) is not the same spot: the antenna's
    /// place ahead of the axle is taken out, so only how the wheels were put on their marks is left, and twice an error in
    /// that place (<i>Antenna pivot distance</i>).</summary>
    public const double TractorMaxApartAlongM = 1.0;
    /// <summary>No fix for this long (ms) while measuring: the board is silent.</summary>
    public const long SilentMs = 2_000;
    /// <summary>The second way not measured this long (ms) after the first: started again.</summary>
    public const long WaitMs = 30 * 60_000;
    /// <summary>The setting's own limit (degrees, <c>ConnectionConfig.ImplementGpsRollZero</c>).</summary>
    public const double MaxZeroDeg = 20.0;

    // a refusal's short name: the page and the log put it into words
    public const string NotRtk = "not_rtk";
    public const string NoRoll = "no_roll";
    public const string NoHeading = "no_heading";
    public const string Moved = "moved";
    public const string Silent = "silent";
    public const string TooFew = "too_few";
    public const string Unsteady = "unsteady";
    public const string NotTurned = "not_turned";
    public const string NotSamePlace = "not_same_place";
    public const string ZeroTooBig = "zero_too_big";

    private const double EarthRadiusM = 6_371_000;

    // What every fix of a way must be, as the card shows it live before and while it measures (Add refuses a way on the
    // first fix that is not).
    /// <summary>RTK fixed: a dual receiver's roll reads 0 without it.</summary>
    public static bool IsRtkFixed(in RollTurnFix fix) => fix.FixQuality == 4;
    /// <summary>With the antennas' heading (a dual receiver's <c>$PAOGI</c>): without it the turn and the spot can't be
    /// checked.</summary>
    public static bool HasDualHeading(in RollTurnFix fix) => fix.HasDualHeading && double.IsFinite(fix.Heading);
    /// <summary>Standing still: under <see cref="MaxSpeedKmh"/>; a speed below 0, or no number, is not (Sourcery on
    /// fork #651).</summary>
    public static bool IsStill(in RollTurnFix fix) => fix.SpeedKmh >= 0 && fix.SpeedKmh < MaxSpeedKmh;

    /// <summary>A rule for an implement (<paramref name="maxAlongM"/> <see cref="MaxApartAlongM"/>) or a tractor
    /// (<see cref="TractorMaxApartAlongM"/>).</summary>
    public RollTurnZero(double maxAlongM = MaxApartAlongM) => MaxAlongM = maxAlongM;

    /// <summary>How far along the point compared may be from the first way's and still be the same spot (metres).</summary>
    public double MaxAlongM { get; }

    private long _fromMs, _firstAtMs = -1, _lastAtMs, _turnFromMs;
    private int _count;
    private double _mean, _m2;               // Welford's running mean and sum of squares
    private double _sinSum, _cosSum, _headingFirst = double.NaN;
    private int _headingCount;
    private double _latSum, _lonSum, _lon0;   // the longitudes from the way's first, across ±180

    /// <summary>Where it is.</summary>
    public RollTurnStep Step { get; private set; }

    /// <summary>The first way, once measured (kept while the second is measured again).</summary>
    public RollTurnWay? First { get; private set; }

    /// <summary>Starts the first way: the fixes arriving from <paramref name="nowMs"/> on are measured. Starts again
    /// from wherever it was.</summary>
    public void Begin(long nowMs)
    {
        First = null;
        StartWay(RollTurnStep.FirstWay, nowMs);
    }

    /// <summary>Starts the second way (the implement turned round on the same spot); false unless the first way is
    /// measured and nothing is being measured.</summary>
    public bool Second(long nowMs)
    {
        // not from a first way older than the wait, which the look has not ended yet (Sourcery on fork #651)
        if (Step != RollTurnStep.TurnRound || nowMs - _turnFromMs > WaitMs) return false;
        StartWay(RollTurnStep.SecondWay, nowMs);
        return true;
    }

    /// <summary>Stops it; null when nothing was started.</summary>
    public RollTurnNews? Cancel()
    {
        if (Step == RollTurnStep.Idle) return null;
        var news = News(RollTurnEnd.Cancelled, null, Measuring ? WaySoFar() : null);
        Step = RollTurnStep.Idle;
        First = null;
        return news;
    }

    /// <summary>The seconds of the measure still to go (0 when nothing is measured).</summary>
    public double SecondsLeft => !Measuring ? 0
        : _firstAtMs < 0 ? MeasureMs / 1000.0
        : Math.Max(0, MeasureMs - (_lastAtMs - _firstAtMs)) / 1000.0;

    private bool Measuring => Step is RollTurnStep.FirstWay or RollTurnStep.SecondWay;

    /// <summary>A fix heard at <paramref name="arrivedMs"/> is one the way being measured takes (or refuses), not one
    /// heard before its press: the service pins the board followed to the first way's first such fix.</summary>
    public bool Measures(long arrivedMs) => Measuring && arrivedMs >= _fromMs;

    private void StartWay(RollTurnStep step, long nowMs)
    {
        Step = step;
        _fromMs = nowMs;
        _firstAtMs = -1;
        _lastAtMs = nowMs;
        _count = 0;
        _mean = 0; _m2 = 0;
        _sinSum = 0; _cosSum = 0; _headingFirst = double.NaN; _headingCount = 0;
        _latSum = 0; _lonSum = 0;
    }

    /// <summary>A fix heard at <paramref name="arrivedMs"/>. While a way is measured it is taken, or the way refused;
    /// the way's last fix ends it. <paramref name="antennaRightM"/>, <paramref name="invert"/> and
    /// <paramref name="antennaAheadM"/> are the settings (<i>Antenna right of centre</i>, <i>Invert roll</i>; a tractor's
    /// antenna ahead of its rear axle) the run started with, put on both ways alike when both are
    /// in (the service stops the run when they change: Sourcery on fork #651): each way keeps the antenna's place and the
    /// roll as sent. Every fix must have the antennas' heading (a dual receiver's
    /// <c>$PAOGI</c>; an IMU's on a <c>$PANDA</c> drifts): without it the turn round and the spot can't be checked, and a
    /// zero would be kept unchecked. Fixes more than <see cref="SilentMs"/> apart refuse the way, as the look does when
    /// it comes in time: a host loop held up across the gap did not (Sourcery on fork #651); so does a first fix more
    /// than that after the press, as the look would have (the same rule, <c>Math.Max(_lastAtMs, _fromMs)</c>).</summary>
    /// <returns>What it came to, when it came to something; null while it goes on or with nothing being measured.</returns>
    public RollTurnNews? Add(in RollTurnFix fix, long arrivedMs, double antennaRightM, bool invert, double antennaAheadM = 0)
    {
        if (!Measuring || arrivedMs < _fromMs) return null;
        if (arrivedMs - Math.Max(_lastAtMs, _fromMs) > SilentMs) return Refuse(Silent);
        if (!IsRtkFixed(fix)) return Refuse(NotRtk);
        if (!double.IsFinite(fix.Roll)) return Refuse(NoRoll);
        if (!HasDualHeading(fix)) return Refuse(NoHeading);
        if (!IsStill(fix)) return Refuse(Moved);
        if (double.IsNaN(_headingFirst)) _headingFirst = fix.Heading;
        else if (Math.Abs(AngleDiff(fix.Heading, _headingFirst)) > MaxHeadingSpreadDeg) return Refuse(Moved);
        double h = fix.Heading * Math.PI / 180;
        _sinSum += Math.Sin(h); _cosSum += Math.Cos(h); _headingCount++;
        if (_firstAtMs < 0) _firstAtMs = arrivedMs;
        _lastAtMs = Math.Max(_lastAtMs, arrivedMs);
        if (_count == 0) _lon0 = fix.Longitude;
        _count++;
        double d = fix.Roll - _mean;
        _mean += d / _count;
        _m2 += d * (fix.Roll - _mean);
        _latSum += fix.Latitude; _lonSum += WrapLongitude(fix.Longitude - _lon0);
        if (_lastAtMs - _firstAtMs < MeasureMs) return null;

        var way = WaySoFar();
        if (way.Count < MinFixes) return Refuse(TooFew);
        if (way.SdDeg > MaxSdDeg) return Refuse(Unsteady);
        if (Step == RollTurnStep.FirstWay)
        {
            First = way;
            Step = RollTurnStep.TurnRound;
            _turnFromMs = arrivedMs;
            return News(RollTurnEnd.FirstWayDone, null, null);
        }
        return BothWays(First!.Value, way, antennaRightM, antennaAheadM, invert);
    }

    /// <summary>On a timer: a board gone silent while measuring, or a second way never measured.</summary>
    public RollTurnNews? Look(long nowMs)
    {
        if (Measuring && nowMs - Math.Max(_lastAtMs, _fromMs) > SilentMs) return Refuse(Silent);
        if (Step == RollTurnStep.TurnRound && nowMs - _turnFromMs > WaitMs)
        {
            var news = News(RollTurnEnd.Expired, null, null);
            Step = RollTurnStep.Idle;
            First = null;
            return news;
        }
        return null;
    }

    private RollTurnNews BothWays(RollTurnWay first, RollTurnWay second, double antennaRightM, double antennaAheadM, bool invert)
    {
        double sign = invert ? -1 : 1;
        double zero = sign * (first.RollDeg + second.RollDeg) / 2;
        double ground = sign * (first.RollDeg - second.RollDeg) / 2;
        // every fix had a heading (Add), so each way has one; a number that is none is refused, never kept unchecked
        var (turn, across, along) = Apart(first, second.Latitude, second.Longitude, second.HeadingDeg, antennaRightM, antennaAheadM);
        var where = new RollTurnLive(turn, AngleDiff(second.HeadingDeg, first.HeadingDeg + 180), across, along)
            { MaxAlongM = MaxAlongM };   // the card's rule too
        string? why = !where.TurnedRound ? NotTurned
            : !where.SameSpot ? NotSamePlace
            : !(Math.Abs(zero) <= MaxZeroDeg) ? ZeroTooBig
            : null;
        var news = new RollTurnNews(why == null ? RollTurnEnd.Kept : RollTurnEnd.Refused, why, first, second, null,
            zero, ground, turn, across, along);
        // kept, or a zero no setting can hold: done, the first way dropped (RollTurnEnd.Refused says so). Not turned round
        // or not the same spot: the first way is kept and the second is measured again once the implement is put right.
        Step = why is null or ZeroTooBig ? RollTurnStep.Idle : RollTurnStep.TurnRound;
        if (Step == RollTurnStep.Idle) First = null;
        return news;
    }

    /// <summary>Where the implement or tractor stands now against its first way, from <paramref name="fix"/>, for the card
    /// while it is turned round (the end's own sums, with this fix in place of the second way's means); null before the
    /// first way is measured, or with no place or no antennas' heading in the fix. <paramref name="antennaRightM"/> and
    /// <paramref name="antennaAheadM"/> as for <see cref="Add"/>.</summary>
    public RollTurnLive? Live(in RollTurnFix fix, double antennaRightM, double antennaAheadM = 0)
    {
        if (First is not { } first || !HasDualHeading(fix) || !double.IsFinite(fix.Latitude) || !double.IsFinite(fix.Longitude))
            return null;
        var (turn, across, along) = Apart(first, fix.Latitude, fix.Longitude, fix.Heading, antennaRightM, antennaAheadM);
        return new RollTurnLive(turn, AngleDiff(fix.Heading, first.HeadingDeg + 180), across, along) { MaxAlongM = MaxAlongM };
    }

    /// <summary>What the card shows live of <paramref name="fix"/>, the last heard (<paramref name="heard"/>: in the
    /// last 2 s): the checks every fix of a way must pass and, once the first way is measured, whether it is turned round
    /// on the same spot (<paramref name="live"/>, null before).</summary>
    public RollTurnChecks Checks(in RollTurnFix fix, bool heard, double antennaRightM, out RollTurnLive? live,
        double antennaAheadM = 0)
    {
        live = null;
        if (!heard) return RollTurnChecks.None;
        var c = RollTurnChecks.Heard;
        if (IsRtkFixed(fix)) c |= RollTurnChecks.RtkFixed;
        if (double.IsFinite(fix.Roll)) c |= RollTurnChecks.RollRead;
        if (HasDualHeading(fix)) c |= RollTurnChecks.DualHeading;
        if (IsStill(fix) && !TurnedSinceTheWaysFirstFix(fix)) c |= RollTurnChecks.Still;
        live = Live(fix, antennaRightM, antennaAheadM);
        if (live is { TurnedRound: true }) c |= RollTurnChecks.TurnedRound;
        if (live is { SameSpot: true }) c |= RollTurnChecks.SameSpot;
        return c;
    }

    // A way being measured refuses a fix more than MaxHeadingSpreadDeg from its first fix's heading as moved (Add): the
    // card's Still is red then too (Sourcery on fork #653).
    private bool TurnedSinceTheWaysFirstFix(in RollTurnFix fix) =>
        Measuring && !double.IsNaN(_headingFirst) && HasDualHeading(fix)
        && Math.Abs(AngleDiff(fix.Heading, _headingFirst)) > MaxHeadingSpreadDeg;

    // How far a place and heading are from the first way's: the turn (0 to 180) and the point compared (the antenna moved
    // left by its place right of the centre, along each way's right, and back by its place ahead, along each way's heading:
    // an implement's centre line, a tractor's rear axle) across and along the first way.
    private static (double Turn, double Across, double Along) Apart(RollTurnWay first, double lat, double lon,
        double headingDeg, double antennaRightM, double antennaAheadM)
    {
        double turn = Math.Abs(AngleDiff(headingDeg, first.HeadingDeg));
        double h1 = first.HeadingDeg * Math.PI / 180, h2 = headingDeg * Math.PI / 180;
        double latRad = first.Latitude * Math.PI / 180;
        double dn = (lat - first.Latitude) * Math.PI / 180 * EarthRadiusM;
        double de = WrapLongitude(lon - first.Longitude) * Math.PI / 180 * EarthRadiusM * Math.Cos(latRad);
        // the point = the antenna - right x (cos h, -sin h) - ahead x (sin h, cos h), east and north, each way's own h
        double ce = de - antennaRightM * Math.Cos(h2) + antennaRightM * Math.Cos(h1)
            - antennaAheadM * Math.Sin(h2) + antennaAheadM * Math.Sin(h1);
        double cn = dn + antennaRightM * Math.Sin(h2) - antennaRightM * Math.Sin(h1)
            - antennaAheadM * Math.Cos(h2) + antennaAheadM * Math.Cos(h1);
        return (turn, ce * Math.Cos(h1) - cn * Math.Sin(h1), ce * Math.Sin(h1) + cn * Math.Cos(h1));
    }

    private RollTurnNews Refuse(string why)
    {
        var news = News(RollTurnEnd.Refused, why, WaySoFar());
        // the first way from the start again; the second way from the turn round, the first way kept
        if (Step == RollTurnStep.FirstWay) { Step = RollTurnStep.Idle; First = null; }
        else Step = RollTurnStep.TurnRound;
        return news;
    }

    private RollTurnNews News(RollTurnEnd end, string? why, RollTurnWay? partial) =>
        new(end, why, First, null, partial, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN);

    private RollTurnWay WaySoFar() => new(
        _count > 0 ? _mean : double.NaN,
        _count > 1 ? Math.Sqrt(_m2 / (_count - 1)) : double.NaN,
        _count,
        _headingCount > 0 ? Normalize(Math.Atan2(_sinSum, _cosSum) * 180 / Math.PI) : double.NaN,
        _count > 0 ? _latSum / _count : double.NaN,
        _count > 0 ? WrapLongitude(_lon0 + _lonSum / _count) : double.NaN);

    // b to a, -180 to 180
    private static double AngleDiff(double a, double b)
    {
        double d = (a - b) % 360;
        if (d > 180) d -= 360;
        if (d < -180) d += 360;
        return d;
    }

    private static double Normalize(double deg) => ((deg % 360) + 360) % 360;

    // -180 to 180: a longitude, or the shortest difference between two (across ±180, Sourcery on fork #651)
    private static double WrapLongitude(double deg) => Normalize(deg + 180) - 180;
}
