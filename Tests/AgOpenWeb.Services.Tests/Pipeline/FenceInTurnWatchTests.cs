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

        // The same fence given new points (the app replaces an outline's points, and never moves the points of the
        // one in use) is another outline too.
        var fence = Square();
        watch.Forget();
        Assert.That(watch.Look(fence, new Vec3(44, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine));
        fence.Points = Square(east: 47).Points;
        Assert.That(watch.Look(fence, new Vec3(44, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "new points: measured afresh");
        Assert.That(watch.Look(fence, new Vec3(44.6, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.FurtherOver));
    }

    [Test]
    public void A_corner_moved_a_millimetre_across_a_centimetre_step_keeps_the_start()
    {
        // The stamp rounds each coordinate to the centimetre, so 50.004 -> 50.006 changes it (Sourcery on fork #686).
        // Measured afresh there, the start would be the 0.4 m the turn had already taken the implement over, and it
        // could go 0.5 m further: compared corner by corner, the start stays the turn's own.
        var fence = Square(east: 50.004);
        var moved = Square(east: 50.006);
        var watch = new FenceInTurnWatch();
        Assert.Multiple(() =>
        {
            Assert.That(moved.OutlineStamp, Is.Not.EqualTo(fence.OutlineStamp), "a millimetre across a rounding step: another stamp");
            Assert.That(watch.Look(fence, new Vec3(40, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "the start, all inside");
            Assert.That(watch.Look(fence, new Vec3(46.4, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "0.396 m over");
            Assert.That(watch.Look(moved, new Vec3(46.4, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "the fence replaced");
            Assert.That(watch.Look(moved, new Vec3(46.7, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.FurtherOver),
                "0.694 m over: held to the turn's start, not to where the implement was when the fence was replaced");
            Assert.That(watch.OverAtStart, Is.EqualTo(0));
        });
    }

    [Test]
    public void Edits_that_add_up_past_a_centimetre_are_held_to_the_starts_outline_and_measure_it_afresh()
    {
        // Two edits of 8 mm each: the first keeps the start, the second is 16 mm from the outline the start was
        // measured on (8 mm from the last) and measures it afresh, so small edits never creep (Sourcery on fork #686).
        var watch = new FenceInTurnWatch();
        Assert.Multiple(() =>
        {
            Assert.That(watch.Look(Square(), new Vec3(40, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "the start, all inside");
            Assert.That(watch.Look(Square(east: 49.992), new Vec3(46.39, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine),
                "8 mm in: the start kept, 0.398 m over");
            Assert.That(watch.Look(Square(east: 49.984), new Vec3(46.39, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine),
                "16 mm in from the start's outline: measured afresh, 0.406 m over");
            Assert.That(watch.Look(Square(east: 49.984), new Vec3(46.6, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine),
                "0.616 m over, 0.21 m further than the new start");
            Assert.That(watch.Look(Square(east: 49.984), new Vec3(46.95, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.FurtherOver),
                "0.966 m over, 0.56 m further than the new start");
        });
    }

    [Test]
    public void The_starts_outline_changed_in_place_is_not_compared_and_the_start_is_measured_afresh()
    {
        // The watch keeps the start's outline as its list, with a hash of every corner's exact place, and no copy of it
        // (Sourcery on fork #686: a copy in proportion to the fence). The app puts a new list in place of an outline's;
        // were the start's list changed in place, the next outline would be compared with corners the start was never
        // measured on: here the east side moved 1 m in, and the new fence 4 mm from that would keep a start of 0 with
        // the implement already 1.4 m over. The hash tells: the start is measured afresh on the new fence.
        var start = Square();
        var watch = new FenceInTurnWatch();
        Assert.That(watch.Look(start, new Vec3(40, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "the start, all inside");
        ulong before = FenceInTurnWatch.HashOf(start.Points);
        start.Points[1] = new BoundaryPoint(49, -50, 0);
        start.Points[2] = new BoundaryPoint(49, 50, 0);
        var replaced = Square(east: 49.004);
        Assert.Multiple(() =>
        {
            Assert.That(FenceInTurnWatch.HashOf(start.Points), Is.Not.EqualTo(before), "the list changed in place: another hash");
            Assert.That(watch.Look(replaced, new Vec3(46.4, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine),
                "1.396 m over the new fence: measured afresh, not held to the start's 0");
            Assert.That(watch.Look(replaced, new Vec3(46.8, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine),
                "1.796 m over, 0.4 m further than the new start");
            Assert.That(watch.Look(replaced, new Vec3(47.0, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.FurtherOver),
                "1.996 m over, 0.6 m further than the new start");
            Assert.That(watch.OverAtStart, Is.EqualTo(0.146).Within(1e-9),
                "the first point 0.6 m further was 0.146 m over at the start measured on the new fence (none was at the old)");
        });
    }

    [Test]
    public void The_outlines_hash_is_of_every_corners_exact_place_and_how_many()
    {
        var corners = Square().Points;
        ulong hash = FenceInTurnWatch.HashOf(corners);
        var copy = Square().Points;
        var nudged = Square().Points;
        nudged[2] = new BoundaryPoint(Math.BitIncrement(50.0), 50, 0);
        var swapped = Square().Points;
        (swapped[0], swapped[1]) = (swapped[1], swapped[0]);
        var shorter = Square().Points;
        shorter.RemoveAt(3);
        Assert.Multiple(() =>
        {
            Assert.That(FenceInTurnWatch.HashOf(copy), Is.EqualTo(hash), "the same corners: the same hash");
            Assert.That(FenceInTurnWatch.HashOf(nudged), Is.Not.EqualTo(hash), "a corner moved by its last bit");
            Assert.That(FenceInTurnWatch.HashOf(swapped), Is.Not.EqualTo(hash), "two corners in each other's place");
            Assert.That(FenceInTurnWatch.HashOf(shorter), Is.Not.EqualTo(hash), "a corner fewer");
        });
    }

    [Test]
    public void A_fence_moved_by_less_than_a_centimetre_keeps_the_start_and_no_point_by_more_than_that()
    {
        // Every corner within a centimetre of the outline the start was measured on keeps the start (Sourcery on fork
        // #686). Each point's distance to the fence then moves by no more than its corners did, a fiftieth of the
        // margin: with the east side moved 8 mm in, the implement 0.484 m over it is not stopped, and 0.524 m over it
        // is.
        var fence = Square(east: 50.004);
        var watch = new FenceInTurnWatch();
        Assert.That(watch.Look(fence, new Vec3(40, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "the start, all inside");
        long stamp = fence.OutlineStamp;
        var moved = Square(east: 49.996);
        Assert.Multiple(() =>
        {
            Assert.That(moved.OutlineStamp, Is.EqualTo(stamp), "corners moved 8 mm within their centimetre: the same stamp");
            Assert.That(watch.Look(moved, new Vec3(46.48, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine),
                "0.484 m over the moved fence, 0.476 m over the fence the start was measured on");
            Assert.That(watch.Look(moved, new Vec3(46.52, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.FurtherOver),
                "0.524 m over the moved fence");
        });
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
    public void A_fence_that_can_t_be_measured_is_said_only_once_it_is_the_fence_whose_stamp_was_read()
    {
        // The host loop replaces the outline's points while the cycle looks: a fence that can't be measured read under
        // the stamp of the one before was said as that one, and stopped AutoSteer though the next look might have read
        // a good fence (Sourcery on fork #686).
        var fence = Square();
        var watch = new FenceInTurnWatch();
        Assert.That(watch.Look(fence, new Vec3(44, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "the start, the right end 2 m inside");
        var broken = Square().Points;
        broken[1] = new BoundaryPoint(double.NaN, -50, 0);
        watch.BeforeCheck = () => { fence.Points = broken; watch.BeforeCheck = null; };
        Assert.Multiple(() =>
        {
            Assert.That(watch.Look(fence, new Vec3(44, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine),
                "replaced after its stamp was read: nothing from this look");
            Assert.That(watch.Watching, Is.False, "the start is forgotten");
            Assert.That(watch.Look(fence, new Vec3(44, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Unread),
                "the next look reads the fence that can't be measured, and says so");
        });

        // One that can't be measured, replaced by a good one between the two reads, is measured at the next look.
        watch.BeforeCheck = () => { fence.Points = Square(east: 47).Points; watch.BeforeCheck = null; };
        Assert.Multiple(() =>
        {
            Assert.That(watch.Look(fence, new Vec3(44, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine),
                "replaced by a good fence after its stamp was read: nothing from this look");
            Assert.That(watch.Look(fence, new Vec3(44, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "a new start: 1 m over");
            Assert.That(watch.Look(fence, new Vec3(44.6, 0, 0), 0, Reach, On), Is.EqualTo(FenceInTurnWatch.Verdict.FurtherOver), "1.6 m over");
        });
    }

    [Test]
    public void A_place_worked_out_with_other_settings_measures_the_start_afresh_from_that_place()
    {
        // The tool offset changed in a turn moves every point at once (Sourcery on fork #686: that move was taken as
        // the turn's and stopped AutoSteer). The pipeline gives each place with the stamp of the settings it was worked
        // out with (the stamp the 100 Hz control loop published with it, and the offset added), so a place the loop
        // has not yet worked out with the new settings still carries the old stamp, and the first place that does
        // carries the new one, however late it comes.
        const int before = 11, after = 22;
        var fence = Square();
        var watch = new FenceInTurnWatch();
        Assert.That(watch.Look(fence, new Vec3(44, 0, 0), 0, Reach, On, before), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "the start, the right end 2 m inside");
        Assert.Multiple(() =>
        {
            Assert.That(watch.Look(fence, new Vec3(44.2, 0, 0), 0, Reach, On, before), Is.EqualTo(FenceInTurnWatch.Verdict.Fine),
                "the old settings' place, held to its start");
            Assert.That(watch.Look(fence, new Vec3(46.6, 0, 0), 0, Reach, On, after), Is.EqualTo(FenceInTurnWatch.Verdict.Fine),
                "moved 2.4 m by the new offset: measured afresh, 0.6 m over");
            Assert.That(watch.Look(fence, new Vec3(47.0, 0, 0), 0, Reach, On, after), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "1.0 m over");
            Assert.That(watch.Look(fence, new Vec3(47.2, 0, 0), 0, Reach, On, after), Is.EqualTo(FenceInTurnWatch.Verdict.FurtherOver),
                "1.2 m over: held to the first place the new settings gave, the settings unchanged since");
        });

        // The settings put back are another change too.
        Assert.Multiple(() =>
        {
            Assert.That(watch.Look(fence, new Vec3(46.6, 0, 0), 0, Reach, On, after), Is.EqualTo(FenceInTurnWatch.Verdict.Fine), "a new start: 0.6 m over");
            Assert.That(watch.Look(fence, new Vec3(44.2, 0, 0), 0, Reach, On, before), Is.EqualTo(FenceInTurnWatch.Verdict.Fine),
                "back to the old settings: measured afresh, 1.8 m inside");
            Assert.That(watch.Look(fence, new Vec3(46.6, 0, 0), 0, Reach, On, before), Is.EqualTo(FenceInTurnWatch.Verdict.FurtherOver),
                "0.6 m over with the old settings: held to their start");
        });
    }
}
