// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Services.Pipeline;
using NUnit.Framework;

namespace AgOpenWeb.Services.Tests.Pipeline;

/// <summary>
/// The fence and hard obstacle guards stop their look at a planned turn's start only while the tractor can
/// still join that turn (<see cref="GpsPipelineService.LookToTurnToJoin(double, List{Vec3}, double, IReadOnlyList{Vec3}, double, double, double)"/>):
/// on the line, going the turn's way, the start ahead of it and on the line. With the search planner a turn
/// driven wide was handed back far off the next pass or facing back, the next turn's start was behind the
/// tractor or beside it, and the look stopped there and looked nowhere (the beta robot, 13 Dec 2026).
/// Sourcery on fork #681: a start behind the tractor, or beside the line, with the tractor on its line and
/// going the turn's way. Fork only.
/// </summary>
[TestFixture]
public class TurnToJoinLookTests
{
    private const double Look = 7;
    // A pass running north along easting 0; the tractor on it at northing 0, heading north.
    private static readonly List<Vec3> Line = new() { new Vec3(0, -100, 0), new Vec3(0, 100, 0) };

    // A turn whose first piece runs north from (e, n), then turns away east.
    private static List<Vec3> TurnFrom(double e, double n) =>
        new() { new Vec3(e, n, 0), new Vec3(e, n + 2, 0), new Vec3(e + 2, n + 4, 0) };

    private static double LookFor(List<Vec3>? turn, double xte = 0, IReadOnlyList<Vec3>? line = null,
        double e = 0, double heading = 0)
        => GpsPipelineService.LookToTurnToJoin(Look, turn, xte, line ?? Line, e, 0, heading);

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
        Assert.That(LookFor(TurnFrom(0, 4), xte: 2), Is.EqualTo(Look));

    [Test]
    public void The_tractor_going_the_other_way_leaves_the_look_whole() =>
        Assert.That(LookFor(TurnFrom(0, -4), heading: System.Math.PI), Is.EqualTo(Look));

    [Test]
    public void No_line_known_or_no_turn_leaves_the_look_whole()
    {
        Assert.That(GpsPipelineService.LookToTurnToJoin(Look, TurnFrom(0, 4), 0, null, 0, 0, 0), Is.EqualTo(Look));
        Assert.That(LookFor(null), Is.EqualTo(Look));
        Assert.That(LookFor(TurnFrom(0, 4), xte: double.NaN), Is.EqualTo(Look));
    }

    [Test]
    public void An_AB_lines_pass_is_a_line_without_ends()
    {
        // An AB line's pass is its two points, steered past both: B 100 m from A (an A+ line) in a field
        // 500 m long. A turn at the end of the field starts far past B, on the line all the same.
        var ab = new List<Vec3> { new Vec3(0, -300, 0), new Vec3(0, -200, 0) };
        Assert.That(LookFor(TurnFrom(0, 4), line: ab), Is.EqualTo(4).Within(1e-9));
        Assert.That(LookFor(TurnFrom(6, 4), line: ab), Is.EqualTo(Look), "6 m beside the line, past B too");
    }

    [Test]
    public void A_start_beside_a_bent_line_is_measured_from_the_bend()
    {
        // The line bends east 3 m ahead (a Go around bend): a start 3.5 m east, 5 m ahead, is on it.
        var bent = new List<Vec3> { new Vec3(0, -100, 0), new Vec3(0, 3, 0), new Vec3(3.5, 6, 0), new Vec3(3.5, 100, 0) };
        Assert.That(LookFor(TurnFrom(3.5, 5), line: bent), Is.EqualTo(5).Within(1e-9));
        Assert.That(LookFor(TurnFrom(3.5, 5)), Is.EqualTo(Look), "on the straight line the same start is 3.5 m beside it");
    }
}
