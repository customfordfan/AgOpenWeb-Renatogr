// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Reflection;
using AgOpenWeb.Models.Base;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services.YouTurn.Planner;

namespace AgOpenWeb.Services.Tests.Planner;

/// <summary>
/// The hard fence guard with the search planner making the turns and wheels slower than a turn asks (fork only).
/// A turn driven wide was handed back up to 17 m off the next pass, or facing back the way the tractor came, and the
/// planner laid the next turn out at once. The guard's look stopped at that turn's start, which was behind the tractor
/// or far beside it, so it looked nowhere: the tractor was steered back towards its pass, or along it the wrong way,
/// across the fence, the implement up to 3.3 m over it before the tractor itself was outside and AutoSteer went off
/// (the beta robot on 7ed828ed, the night of 13 Dec 2026: 71 cases at 12 km/h). The look now stops at a planned turn's
/// start only while the tractor can join that turn: on the line and going the way the turn sets off.
/// <para>The rig's own steering turns the wheels at once; here they turn at most <c>rate</c> degrees a second, as the
/// beta robot's simulator does with the wheel speed measured on a tractor (15°/s when not measured).</para>
/// </summary>
[TestFixture]
public class PlannedTurnFenceTests
{
    /// <summary>How far an end of the implement may go over a hard fence before the guard stops it (HardFenceGuard).</summary>
    private const double GuardAllowance = 0.5;

    private static readonly FieldInfo PoseE = PoseField("_e"), PoseN = PoseField("_n"), PoseH = PoseField("_h");

    private static FieldInfo PoseField(string name) =>
        typeof(PlannedTurnRig).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)
        ?? throw new InvalidOperationException($"PlannedTurnRig has no {name}: the tractor's pose is kept elsewhere now");

    // A farm field of the corpus, its first track, the 6 m implement 1 m behind the pivot, a hard fence, the turns in
    // order; wheels turning at most 15°/s and 10°/s.
    [TestCase("Baetas", 15.0), TestCase("Tapada da Casa", 10.0), TestCase("Olival", 10.0), TestCase("Quinta Torta", 15.0), TestCase("Quinta Torta", 10.0)]
    public void With_slow_wheels_the_implement_never_goes_over_a_hard_fence(string fieldName, double rate)
    {
        var field = PlannerCorpus.Farm.Single(f => f.Name == fieldName);
        var rigCase = new CorpusCase(field, 0, PlannerCorpus.Rigs.Single(r => r.Name == "6m-r6"), true, new TurnMode(TurnOrder.Normal), "normal");
        using var rig = new PlannedTurnRig(rigCase);
        var judge = new TurnJudge(rigCase.Inputs);
        rig.PutOn(0, rig.Planner!.Stretches(0)[0].Entry(Along.WithTrack) + 5, Along.WithTrack);

        double wheels = 0, worst = double.NegativeInfinity;
        string worstWhen = "", off = "never";
        for (int i = 0; i < 6000; i++)
        {
            var r = FixWithSlowWheels(rig, ref wheels, rate);
            double past = ImplementPastFence(rig, judge, rigCase.Rig.Width);
            if (past > worst) { worst = past; worstWhen = $"fix {i}, pass {r.Guidance?.HowManyPathsAway}, AutoSteer {(rig.AutoSteerOn ? "on" : "off")}"; }
            if (!rig.AutoSteerOn) { off = $"fix {i}: {r.DisengageReason}"; break; }
        }

        Assert.That(worst, Is.LessThanOrEqualTo(GuardAllowance),
            $"an end of the implement {worst:F2} m over the fence ({worstWhen}); AutoSteer off at {off}");
    }

    // One fix of the rig, then the tractor's step made again with the wheels turned towards the app's angle by at most
    // rate degrees a second: the rig steps the pose at the app's angle itself, so the step is made again from where the
    // tractor was, as long as the rig's own.
    private static GpsCycleResult FixWithSlowWheels(PlannedTurnRig rig, ref double wheels, double rate)
    {
        double e = rig.Position.Easting, n = rig.Position.Northing, h = rig.Heading;
        var r = rig.Fix();
        double step = Math.Sqrt(Math.Pow(rig.Position.Easting - e, 2) + Math.Pow(rig.Position.Northing - n, 2));
        double want = rig.Pipeline.SimulatorSteerAngle, most = rate * 0.1;
        wheels += Math.Clamp(want - wheels, -most, most);
        h += step / Wheelbase * Math.Tan(wheels * Math.PI / 180.0);
        e += Math.Sin(h) * step;
        n += Math.Cos(h) * step;
        PoseE.SetValue(rig, e);
        PoseN.SetValue(rig, n);
        PoseH.SetValue(rig, h);
        return r;
    }

    /// <summary>The rig's wheelbase (PlannedTurnRig).</summary>
    private const double Wheelbase = 2.9;

    // How far the further end of the implement (its middle 1 m behind the pivot, as the corpus rigs) is outside the
    // fence, + outside.
    private static double ImplementPastFence(PlannedTurnRig rig, TurnJudge judge, double width)
    {
        double h = rig.Heading;
        double ce = rig.Position.Easting - Math.Sin(h), cn = rig.Position.Northing - Math.Cos(h);
        double worst = double.NegativeInfinity;
        foreach (int side in new[] { -1, 1 })
        {
            double e = ce + side * Math.Cos(h) * width / 2, n = cn - side * Math.Sin(h) * width / 2;
            worst = Math.Max(worst, -judge.FenceDistance(e, n));
        }
        return worst;
    }
}
