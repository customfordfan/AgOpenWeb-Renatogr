// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Services.Pipeline;
using NUnit.Framework;

namespace AgOpenWeb.Services.Tests.Pipeline;

/// <summary>
/// The hard fence while a U-turn is driven (<see cref="FenceInTurnWatch"/>, fork only): each point of the
/// implement may go no more than <see cref="HardFenceGuard.Margin"/> further over the fence than it was when the
/// turn started; the start is measured afresh when the fence or the implement's width changes, when AutoSteer has come
/// on again and after <see cref="FenceInTurnWatch.Forget"/>; a place or a width it can't measure is said, not passed as
/// inside.
/// </summary>
[TestFixture]
public class FenceInTurnWatchTests
{
    // A fence 100 x 100 m round the origin; an 8 m implement (4 m either side of its centre). Heading 0 is north,
    // so the implement lies east-west, its right end east.
    private static BoundaryPolygon Square(double east = 50) => new()
    {
        Points = new[] { (-50.0, -50.0), (east, -50.0), (east, 50.0), (-50.0, 50.0) }
            .Select(p => new BoundaryPoint(p.Item1, p.Item2, 0)).ToList(),
        IsHard = true,
    };

    private const double Reach = 4.0;

    // How many times AutoSteer has come on (GpsPipelineService counts them): the same number all through a turn.
    private const long On = 1;

    [Test]
    public void A_turn_started_inside_is_stopped_once_a_point_is_more_than_half_a_metre_over()
    {
        var fence = Square();
        var watch = new FenceInTurnWatch();
        Assert.Multiple(() =>
        {
            Assert.That(watch.Look(fence, new Vec3(40, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "the start, all inside");
            Assert.That(watch.Watching, Is.True);
            Assert.That(watch.Look(fence, new Vec3(46.4, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "the right end 0.4 m over");
            Assert.That(watch.Look(fence, new Vec3(46.6, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.FurtherOver), "the right end 0.6 m over");
            Assert.That(watch.OverNow, Is.EqualTo(0.6).Within(1e-9));
            Assert.That(watch.OverAtStart, Is.EqualTo(0));
            Assert.That(watch.Watching, Is.False, "a stop forgets the start");
        });
    }

    [Test]
    public void A_turn_started_with_an_end_over_may_go_on_while_it_goes_no_further_than_the_margin()
    {
        // A manual turn on a pass along the west fence: the left end 1 m over when it starts.
        var fence = Square();
        var watch = new FenceInTurnWatch();
        Assert.Multiple(() =>
        {
            Assert.That(watch.Look(fence, new Vec3(-47, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "the start, 1 m over");
            Assert.That(watch.Look(fence, new Vec3(-47.4, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "1.4 m over");
            Assert.That(watch.Look(fence, new Vec3(-40, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "back inside");
            Assert.That(watch.Look(fence, new Vec3(-47.6, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.FurtherOver), "1.6 m over");
            Assert.That(watch.OverNow, Is.EqualTo(1.6).Within(1e-9));
            Assert.That(watch.OverAtStart, Is.EqualTo(1.0).Within(1e-9));
        });
    }

    [Test]
    public void Each_point_is_held_to_its_own_start()
    {
        // The turn starts with the left end 1 m over the west fence and the right end 8 m inside. Turned round on
        // the spot, the right end is now 1 m over where the left end was: the furthest over is still 1 m, but the
        // right end crossed the fence by 1 m.
        var fence = Square();
        var watch = new FenceInTurnWatch();
        Assert.That(watch.Look(fence, new Vec3(-47, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine));
        Assert.That(HardFenceGuard.Over(fence, new Vec3(-47, 0, Math.PI), Math.PI, Reach), Is.EqualTo(1.0).Within(1e-9),
            "turned round, the furthest over is what it was");

        Assert.Multiple(() =>
        {
            Assert.That(watch.Look(fence, new Vec3(-47, 0, Math.PI), Math.PI, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.FurtherOver));
            Assert.That(watch.OverNow, Is.EqualTo(1.0).Within(1e-9));
            Assert.That(watch.OverAtStart, Is.EqualTo(0));
        });
    }

    [Test]
    public void The_start_is_measured_afresh_when_the_fence_changes()
    {
        var watch = new FenceInTurnWatch();
        Assert.That(watch.Look(Square(), new Vec3(44, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "the start, the right end 2 m inside");

        // The east fence moved in to E 47 under the turn: the right end is 1 m over the new fence, and the start
        // is measured against it, not held to the old fence's.
        var movedIn = Square(east: 47);
        Assert.Multiple(() =>
        {
            Assert.That(watch.Look(movedIn, new Vec3(44, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "measured afresh: 1 m over");
            Assert.That(watch.Look(movedIn, new Vec3(44.4, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "1.4 m over");
            Assert.That(watch.Look(movedIn, new Vec3(44.6, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.FurtherOver), "1.6 m over");
        });

        // The same fence edited in place (its points moved, UpdateBounds) is another outline too.
        var fence = Square();
        watch.Forget();
        Assert.That(watch.Look(fence, new Vec3(44, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine));
        fence.Points[1] = new BoundaryPoint(47, -50, 0);
        fence.Points[2] = new BoundaryPoint(47, 50, 0);
        fence.UpdateBounds();
        Assert.That(watch.Look(fence, new Vec3(44, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "edited in place: measured afresh");
        Assert.That(watch.Look(fence, new Vec3(44.6, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.FurtherOver));
    }

    [Test]
    public void The_start_is_measured_afresh_after_Forget_and_when_the_width_changes()
    {
        var fence = Square();
        var watch = new FenceInTurnWatch();
        Assert.That(watch.Look(fence, new Vec3(40, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine));
        watch.Forget();
        Assert.Multiple(() =>
        {
            Assert.That(watch.Watching, Is.False);
            Assert.That(watch.Look(fence, new Vec3(46.6, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "after Forget, 0.6 m over is the start");
        });

        watch.Forget();
        Assert.That(watch.Look(fence, new Vec3(44, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "the right end 2 m inside");
        Assert.Multiple(() =>
        {
            // Sections switched on beside it: 14 m wide, the right end 1 m over, other points looked at.
            Assert.That(watch.Look(fence, new Vec3(44, 0, 0), 0, 7, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "another width: measured afresh");
            Assert.That(watch.Look(fence, new Vec3(44.6, 0, 0), 0, 7, On), Is.EqualTo(FenceInTurnWatch.Verdict.FurtherOver));
        });
    }

    [Test]
    public void A_place_a_heading_or_a_fence_corner_that_is_no_number_is_said_and_never_passed_as_inside()
    {
        var watch = new FenceInTurnWatch();
        var fence = Square();
        Assert.That(watch.Look(fence, new Vec3(40, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine));
        var broken = Square();
        broken.Points[2] = new BoundaryPoint(double.NaN, 50, 0);
        Assert.Multiple(() =>
        {
            Assert.That(watch.Look(fence, new Vec3(double.NaN, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Unread), "a place that is no number");
            Assert.That(watch.Watching, Is.False, "said, the start is forgotten");
            Assert.That(watch.Look(fence, new Vec3(40, double.PositiveInfinity, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Unread), "an infinite place");
            Assert.That(watch.Look(fence, new Vec3(40, 0, 0), double.NaN, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Unread), "a heading that is no number");
            Assert.That(watch.Look(broken, new Vec3(40, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Unread), "a fence corner that is no number");
        });
    }

    [Test]
    public void The_start_is_measured_afresh_when_AutoSteer_has_come_on_again()
    {
        // AutoSteer switched off by another guard of the cycle and on again by a screen before the next cycle: the
        // watch never saw it off, but the count of the times it came on has moved on, and the turn is measured from
        // where the implement is then (Sourcery on fork #686).
        var fence = Square();
        var watch = new FenceInTurnWatch();
        Assert.That(watch.Look(fence, new Vec3(40, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "the start, all inside");
        Assert.Multiple(() =>
        {
            Assert.That(watch.Look(fence, new Vec3(46.6, 0, 0), 0, Reach, On + 1), Is.EqualTo(FenceInTurnWatch.Verdict.Fine),
                "on again: 0.6 m over is the start");
            Assert.That(watch.Look(fence, new Vec3(47.0, 0, 0), 0, Reach, On + 1), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "1.0 m over");
            Assert.That(watch.Look(fence, new Vec3(47.2, 0, 0), 0, Reach, On + 1), Is.EqualTo(FenceInTurnWatch.Verdict.FurtherOver), "1.2 m over");
            Assert.That(watch.OverNow - watch.OverAtStart, Is.EqualTo(0.6).Within(1e-9),
                "0.6 m further over than when AutoSteer came on again, not 1.2 m further than at the turn's start");
        });
    }

    [Test]
    public void A_width_that_changes_without_changing_the_number_of_points_is_measured_afresh()
    {
        // 7.8 m and 8 m wide are both 33 points; each point is somewhere else across the implement, so held to the
        // other width's start the points would be compared with the wrong places (Sourcery on fork #686).
        Assert.That(HardFenceGuard.PointsAcross(3.9), Is.EqualTo(HardFenceGuard.PointsAcross(Reach)));
        var fence = Square();
        var watch = new FenceInTurnWatch();
        Assert.That(watch.Look(fence, new Vec3(40, 0, 0), 0, 3.9, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "the start, 7.8 m wide");
        Assert.Multiple(() =>
        {
            Assert.That(watch.Look(fence, new Vec3(46.6, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine),
                "8 m wide: measured afresh, 0.6 m over");
            Assert.That(watch.Look(fence, new Vec3(47.2, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.FurtherOver), "1.2 m over");
        });
    }

    [TestCase(double.NaN, TestName = "A width that is no number is said")]
    [TestCase(double.PositiveInfinity, TestName = "An infinite width is said")]
    [TestCase(-1.0, TestName = "A width under 0 is said")]
    [TestCase(FenceInTurnWatch.MostReach + 0.01, TestName = "A width wider than any implement is said")]
    [TestCase(1e12, TestName = "A width of a billion kilometres is said, not looked at a point every 25 cm")]
    public void A_width_that_is_no_implement_s_is_said_and_never_passed_as_inside(double reach)
    {
        // Looked at only at the centre, an implement whose width is no number was inside while its ends went over;
        // looked at a point every 25 cm, a width typed a million times too wide stalled the cycle (Sourcery on fork
        // #686).
        var watch = new FenceInTurnWatch();
        Assert.That(watch.Look(Square(), new Vec3(40, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine));
        Assert.Multiple(() =>
        {
            Assert.That(watch.Look(Square(), new Vec3(40, 0, 0), 0, reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Unread));
            Assert.That(watch.Watching, Is.False, "said, the start is forgotten");
        });
    }

    [Test]
    public void The_widest_implement_the_settings_take_and_one_of_no_width_are_looked_at()
    {
        // 64 sections of 50 m: half of it is the most reach; a width of 0 is the implement's centre alone.
        Assert.That(FenceInTurnWatch.MostReach, Is.EqualTo(1600));
        var watch = new FenceInTurnWatch();
        var fence = Square();
        Assert.Multiple(() =>
        {
            Assert.That(watch.Look(fence, new Vec3(0, 0, 0), 0, FenceInTurnWatch.MostReach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "the start");
            Assert.That(watch.Look(fence, new Vec3(0, 0, 0), 0, FenceInTurnWatch.MostReach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "the same place");
            Assert.That(watch.Look(fence, new Vec3(0.6, 0, 0), 0, FenceInTurnWatch.MostReach, On), Is.EqualTo(FenceInTurnWatch.Verdict.FurtherOver),
                "its right end 0.6 m further over");

            watch.Forget();
            Assert.That(watch.Look(fence, new Vec3(49.9, 0, 0), 0, 0, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "no width, the centre inside");
            Assert.That(watch.Look(fence, new Vec3(50.4, 0, 0), 0, 0, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "the centre 0.4 m over");
            Assert.That(watch.Look(fence, new Vec3(50.6, 0, 0), 0, 0, On), Is.EqualTo(FenceInTurnWatch.Verdict.FurtherOver), "the centre 0.6 m over");
        });
    }

    [Test]
    public void A_fence_replaced_just_before_a_look_measures_it_is_never_held_to_the_old_fence_s_start()
    {
        // The host loop replaces the outline's points while the cycle looks (Sourcery on fork #686): the stamp read
        // before the measure is the old fence's and the measure the new one's, so held to the start inside the old
        // fence the right end, 1 m over the new one, stopped AutoSteer though it had not moved.
        var fence = Square();
        var watch = new FenceInTurnWatch();
        Assert.That(watch.Look(fence, new Vec3(44, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "the start, the right end 2 m inside");
        var movedIn = Square(east: 47).Points;
        watch.BeforeMeasure = () => { fence.Points = movedIn; watch.BeforeMeasure = null; };
        Assert.Multiple(() =>
        {
            Assert.That(watch.Look(fence, new Vec3(44, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine),
                "replaced before the measure: nothing from this look");
            Assert.That(watch.Watching, Is.False, "the start is forgotten");
            Assert.That(watch.Look(fence, new Vec3(44, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "a new start: 1 m over");
            Assert.That(watch.Look(fence, new Vec3(44.4, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "1.4 m over");
            Assert.That(watch.Look(fence, new Vec3(44.6, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.FurtherOver),
                "1.6 m over: held to the new fence's start");
        });
    }

    [Test]
    public void A_fence_replaced_while_a_look_measures_it_gives_no_start_from_that_look()
    {
        // Measured on the old fence and stamped with the new one, the start was the old fence's under the new
        // fence's stamp, and the next look on the new fence read the right end 1 m further over though it had not
        // moved (Sourcery on fork #686).
        var fence = Square();
        var watch = new FenceInTurnWatch();
        Assert.That(watch.Look(fence, new Vec3(44, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "the start, the right end 2 m inside");
        var movedIn = Square(east: 47).Points;
        watch.AfterMeasure = () => { fence.Points = movedIn; watch.AfterMeasure = null; };
        Assert.Multiple(() =>
        {
            Assert.That(watch.Look(fence, new Vec3(44, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine),
                "replaced after the measure: nothing from this look");
            Assert.That(watch.Watching, Is.False, "no start kept from a measure of the old fence");
            Assert.That(watch.Look(fence, new Vec3(44, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "a new start: 1 m over");
            Assert.That(watch.Look(fence, new Vec3(44.4, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "1.4 m over");
            Assert.That(watch.Look(fence, new Vec3(44.6, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.FurtherOver), "1.6 m over");
        });
    }

    [Test]
    public void A_change_of_the_settings_that_place_the_implement_measures_the_start_afresh_at_two_looks_running()
    {
        // The tool offset changed in a turn moves every point at once; the place the cycle reads is worked out by the
        // 100 Hz control loop with the settings it read then, so the first look after the change may still see the
        // old place (Sourcery on fork #686: that move was taken as the turn's and stopped AutoSteer).
        const int before = 11, after = 22;
        var fence = Square();
        var watch = new FenceInTurnWatch();
        Assert.That(watch.Look(fence, new Vec3(44, 0, 0), 0, Reach, On, before), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "the start, the right end 2 m inside");
        Assert.Multiple(() =>
        {
            Assert.That(watch.Look(fence, new Vec3(44, 0, 0), 0, Reach, On, after), Is.EqualTo(FenceInTurnWatch.Verdict.Fine),
                "the offset changed, the place still the old settings'");
            Assert.That(watch.Look(fence, new Vec3(46.6, 0, 0), 0, Reach, On, after), Is.EqualTo(FenceInTurnWatch.Verdict.Fine),
                "moved 2.6 m by the new offset: measured afresh, 0.6 m over");
            Assert.That(watch.Look(fence, new Vec3(46.6, 0, 0), 0, Reach, On, after), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "the same place");
            Assert.That(watch.Look(fence, new Vec3(47.0, 0, 0), 0, Reach, On, after), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "1.0 m over");
            Assert.That(watch.Look(fence, new Vec3(47.2, 0, 0), 0, Reach, On, after), Is.EqualTo(FenceInTurnWatch.Verdict.FurtherOver),
                "1.2 m over: held to where the new offset put it, the settings unchanged since");
        });

        // The place already the new settings' at the first look.
        watch.Forget();
        Assert.That(watch.Look(fence, new Vec3(44, 0, 0), 0, Reach, On, before), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "the start");
        Assert.Multiple(() =>
        {
            Assert.That(watch.Look(fence, new Vec3(46.6, 0, 0), 0, Reach, On, after), Is.EqualTo(FenceInTurnWatch.Verdict.Fine),
                "the offset changed and the place with it: measured afresh");
            Assert.That(watch.Look(fence, new Vec3(46.6, 0, 0), 0, Reach, On, after), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "measured afresh again");
            Assert.That(watch.Look(fence, new Vec3(47.2, 0, 0), 0, Reach, On, after), Is.EqualTo(FenceInTurnWatch.Verdict.FurtherOver), "1.2 m over");
        });
    }
}
