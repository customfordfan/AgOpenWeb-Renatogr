// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.Track;
using AgOpenWeb.Services.Geometry;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Pipeline;
using AgOpenWeb.Services.YouTurn;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;

namespace AgOpenWeb.Services.Tests.Pipeline;

/// <summary>
/// The fence and hard obstacle guards stop their look at a planned turn's start only while the tractor can
/// still join that turn (<see cref="GpsPipelineService.LookToTurnToJoin(double, List{Vec3}, GuidanceStep.SteeredLine?, double, double, double)"/>):
/// going the turn's way, the start ahead of it, and the tractor and the start both on the line and on the same
/// side of it. With the search planner a turn driven wide was handed back far off the next pass or facing back,
/// the next turn's start was behind the tractor or beside it, and the look stopped there and looked nowhere (the
/// beta robot, 13 Dec 2026). Sourcery on fork #681: a start behind the tractor or beside the line; then the
/// tractor's own distance to the line, a line of two points that is not an AB line, a closed line's last piece,
/// a start on the other side of the line, and a line kept from another track, pass or nudge. Fork only.
/// </summary>
[TestFixture]
public class TurnToJoinLookTests
{
    private const double Look = 7;
    // A pass running north along easting 0; the tractor on it at northing 0, heading north.
    private static readonly GuidanceStep.SteeredLine Line =
        Steered(new List<Vec3> { new Vec3(0, -100, 0), new Vec3(0, 100, 0) }, ab: false);

    private static GuidanceStep.SteeredLine Steered(List<Vec3> points, bool ab = false, bool closed = false) =>
        new(points, ab, closed);

    // A turn whose first piece runs north from (e, n), then turns away east.
    private static List<Vec3> TurnFrom(double e, double n) =>
        new() { new Vec3(e, n, 0), new Vec3(e, n + 2, 0), new Vec3(e + 2, n + 4, 0) };

    private static double LookFor(List<Vec3>? turn, GuidanceStep.SteeredLine? line = null,
        double e = 0, double heading = 0)
        => GpsPipelineService.LookToTurnToJoin(Look, turn, line ?? Line, e, 0, heading);

    [Test]
    public void A_turn_starting_ahead_on_the_line_stops_the_look_at_its_start() =>
        Assert.That(LookFor(TurnFrom(0, 4)), Is.EqualTo(4).Within(1e-9));

    [Test]
    public void A_turn_starting_further_on_than_the_look_leaves_it_whole() =>
        Assert.That(LookFor(TurnFrom(0, 30)), Is.EqualTo(Look));

    [Test]
    public void A_turn_whose_start_the_tractor_has_passed_leaves_the_look_whole() =>
        Assert.That(LookFor(TurnFrom(0, -3)), Is.EqualTo(Look),
            "passed without being joined, the look stopped behind the tractor and covered nothing");

    [Test]
    public void A_turn_starting_beside_the_line_leaves_the_look_whole() =>
        Assert.That(LookFor(TurnFrom(6, 4)), Is.EqualTo(Look),
            "following the line never reaches a start 6 m beside it");

    [Test]
    public void A_turn_starting_just_beside_the_line_still_stops_the_look() =>
        Assert.That(LookFor(TurnFrom(1.2, 4)), Is.EqualTo(4).Within(1e-9));

    [Test]
    public void The_tractor_off_the_line_leaves_the_look_whole() =>
        Assert.That(LookFor(TurnFrom(2, 4), e: 2), Is.EqualTo(Look),
            "2 m off the line: the turn's start beside it too, the tractor is not on the line it was planned from");

    [Test]
    public void The_tractor_and_the_start_on_two_sides_of_the_line_leave_the_look_whole()
    {
        // Each within 1.5 m of the line, but 2.4 m from each other across it: the turn is joined only
        // within 1.5 m of its path.
        Assert.That(LookFor(TurnFrom(1.2, 4), e: -1.2), Is.EqualTo(Look));
        Assert.That(LookFor(TurnFrom(-1.0, 4), e: -1.2), Is.EqualTo(4).Within(1e-9), "the same side");
    }

    [Test]
    public void The_tractor_going_the_other_way_leaves_the_look_whole() =>
        Assert.That(LookFor(TurnFrom(0, -4), heading: System.Math.PI), Is.EqualTo(Look));

    [Test]
    public void No_line_known_or_no_turn_leaves_the_look_whole()
    {
        Assert.That(GpsPipelineService.LookToTurnToJoin(Look, TurnFrom(0, 4), null, 0, 0, 0), Is.EqualTo(Look));
        Assert.That(LookFor(null), Is.EqualTo(Look));
        Assert.That(LookFor(TurnFrom(0, 4), Steered(new List<Vec3> { new Vec3(0, 0, 0) })), Is.EqualTo(Look),
            "a line of one point");
        Assert.That(LookFor(TurnFrom(0, 4), Steered(new List<Vec3> { new Vec3(0, 0, 0), new Vec3(0, 0, 0) }, ab: true)),
            Is.EqualTo(Look), "an AB line with its two points at one place");
    }

    [Test]
    public void An_AB_lines_pass_is_a_line_without_ends()
    {
        // An AB line's pass is its two points, steered past both: B 100 m from A (an A+ line) in a field
        // 500 m long. A turn at the end of the field starts far past B, on the line all the same.
        var ab = Steered(new List<Vec3> { new Vec3(0, -300, 0), new Vec3(0, -200, 0) }, ab: true);
        Assert.That(LookFor(TurnFrom(0, 4), ab), Is.EqualTo(4).Within(1e-9));
        Assert.That(LookFor(TurnFrom(6, 4), ab), Is.EqualTo(Look), "6 m beside the line, past B too");
    }

    [Test]
    public void A_curve_of_two_points_is_measured_to_its_ends()
    {
        // A curve with two points (a piece of a lap, a short recorded line) is not steered past its end:
        // a start 2 m past its last point is not on it. The same two points as an AB line are.
        var points = new List<Vec3> { new Vec3(0, -100, 0), new Vec3(0, 2, 0) };
        Assert.That(LookFor(TurnFrom(0, 4), Steered(points, ab: false)), Is.EqualTo(Look));
        Assert.That(LookFor(TurnFrom(0, 4), Steered(points, ab: true)), Is.EqualTo(4).Within(1e-9));
    }

    [Test]
    public void A_closed_line_is_measured_to_its_piece_from_the_last_point_back_to_the_first()
    {
        // A lap round a 20 x 20 m square whose last piece, back from (0, -10) to (0, 10), runs north along
        // easting 0, the tractor on it.
        var points = new List<Vec3> { new Vec3(0, 10, 0), new Vec3(20, 10, 0), new Vec3(20, -10, 0), new Vec3(0, -10, 0) };
        Assert.That(LookFor(TurnFrom(0, 4), Steered(points, closed: true)), Is.EqualTo(4).Within(1e-9));
        Assert.That(LookFor(TurnFrom(0, 4), Steered(points, closed: false)), Is.EqualTo(Look),
            "open, the same points have no piece along easting 0: the tractor is 10 m from them");
    }

    [Test]
    public void A_start_beside_a_bent_line_is_measured_from_the_bend()
    {
        // The line bends east 3 m ahead (a Go around bend): a start 3.5 m east, 5 m ahead, is on it.
        var bent = Steered(new List<Vec3> { new Vec3(0, -100, 0), new Vec3(0, 3, 0), new Vec3(3.5, 6, 0), new Vec3(3.5, 100, 0) });
        Assert.That(LookFor(TurnFrom(3.5, 5), bent), Is.EqualTo(5).Within(1e-9));
        Assert.That(LookFor(TurnFrom(3.5, 5)), Is.EqualTo(Look), "on the straight line the same start is 3.5 m beside it");
    }

    [Test]
    public void The_side_of_the_line_is_plus_right_of_the_way_its_points_run()
    {
        Assert.That(GpsPipelineService.SideOfLine(Line, 1, 0), Is.EqualTo(1).Within(1e-9));
        Assert.That(GpsPipelineService.SideOfLine(Line, -1, 0), Is.EqualTo(-1).Within(1e-9));
        var ab = Steered(new List<Vec3> { new Vec3(0, -300, 0), new Vec3(0, -200, 0) }, ab: true);
        Assert.That(GpsPipelineService.SideOfLine(ab, -2, 50), Is.EqualTo(-2).Within(1e-9));
    }

    // ── The line the guards are given: last cycle's, only while it is still this cycle's ──

    private static (GuidanceStep Step, ConfigurationStore Config) NewStep()
    {
        var config = new ConfigurationStore();
        var step = new GuidanceStep(config, Substitute.For<ITrackGuidanceService>(), new YouTurnGuidanceService(),
            Substitute.For<IAutoSteerService>(), NullLogger.Instance, Substitute.For<IAudioService>(),
            new AgOpenWeb.Services.Track.GoAroundPasses(config, new PolygonOffsetService()));
        return (step, config);
    }

    private static Models.Track.Track Pass(double e) => new()
    {
        Name = "AB", Type = TrackType.ABLine,
        Points = new List<Vec3> { new Vec3(e, -100, 0), new Vec3(e, 100, 0) }
    };

    // The pass offset the cycle steers pass `pass` of `track` at, nudged `nudge`, as GuidanceStep works it out.
    private static double Offset(ConfigurationStore config, Models.Track.Track track, int pass, double nudge) =>
        PassGeometry.Offset(track, pass, config.ActualToolWidth - config.Tool.Overlap, nudge,
            PassGeometry.ToolShift(config.Tool.Offset, true));

    [Test]
    public void The_line_kept_is_given_only_while_the_track_its_points_and_the_pass_are_still_the_cycles()
    {
        var (step, config) = NewStep();
        var track = Pass(0);
        step.Stamp(track);
        step.TrackChosen(3, 0.2);
        var pass3 = Pass(24.2);
        step.KeepLine(pass3, track, Offset(config, track, 3, 0.2));
        Assert.That(step.LastLineNow(track, config)?.Points, Is.SameAs(pass3.Points));
        Assert.That(step.LastLineNow(track, config)?.IsABLine, Is.True);

        step.TrackChosen(4, 0.2); // a lateral move at this cycle's start
        Assert.That(step.LastLineNow(track, config), Is.Null, "the line kept is pass 3's, the tractor now steered to pass 4");

        step.TrackChosen(3, 0.4); // a nudge
        Assert.That(step.LastLineNow(track, config), Is.Null, "the line kept was nudged 0.2 m, now 0.4 m");

        step.TrackChosen(3, 0.2);
        Assert.That(step.LastLineNow(track, config)?.Points, Is.SameAs(pass3.Points), "the same line again");

        Assert.That(step.LastLineNow(Pass(0), config), Is.Null, "another track (another object), same pass and nudge");
        Assert.That(step.LastLineNow(null, config), Is.Null, "no track");

        track.Points = new List<Vec3> { new Vec3(0, -100, 0), new Vec3(0, 120, 0) }; // the line edited
        Assert.That(step.LastLineNow(track, config), Is.Null, "the track's points replaced since");
    }

    [Test]
    public void No_line_kept_yet_gives_none()
    {
        var (step, config) = NewStep();
        Assert.That(step.LastLineNow(Pass(0), config), Is.Null);
    }
}
