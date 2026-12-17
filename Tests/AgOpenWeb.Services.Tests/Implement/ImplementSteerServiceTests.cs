// AgOpenWeb
// Copyright (C) 2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.ImplementSteer;
using AgOpenWeb.Services.Implement;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Threading;
using NSubstitute;
using NUnit.Framework;

namespace AgOpenWeb.Services.Tests.Implement;

/// <summary>
/// The host loop's side of steering the tractor for the implement (passive implement steering, phase 8; fork only):
/// the switch and its refusals, the settings given to the cycle, the stops told, and what each vehicle and tool pair
/// learned kept for the next day (T's note on phase 8).
/// </summary>
[TestFixture]
public class ImplementSteerServiceTests
{
    private ConfigurationStore _store = null!;
    private IGpsPipelineService _pipeline = null!;
    private TimerFactory _timers = null!;

    private sealed class TimerFactory : IUiTimerFactory
    {
        public ManualUiTimer? Last;
        public IUiTimer Create() => Last = new ManualUiTimer();
    }
    private string _folder = null!;
    private ImplementSteerService _service = null!;
    private List<string> _told = null!;

    [SetUp]
    public void SetUp()
    {
        _store = new ConfigurationStore();
        _store.Vehicle.Wheelbase = 2.7; _store.Vehicle.HitchLength = 1.5; _store.Vehicle.MaxSteerAngle = 35;
        _store.Tool.IsToolTrailing = true; _store.Tool.IsToolRearFixed = false; _store.Tool.IsToolFrontFixed = false;
        _store.Tool.IsToolTBT = false; _store.Tool.TrailingHitchLength = 4;
        _store.Connections.ImplementGpsEnabled = true;
        _store.Connections.ImplementGpsAntennaBehindHitch = 3;
        _store.ActiveVehicleProfileName = "Puma";
        _store.ActiveToolProfileName = "Drill 3m";
        _pipeline = Substitute.For<IGpsPipelineService>();
        _timers = new TimerFactory();
        _folder = Path.Combine(Path.GetTempPath(), "aow-implsteer-" + Guid.NewGuid().ToString("N"));
        _service = new ImplementSteerService(_store, new InlineUiDispatcher(), _timers, _pipeline, folder: _folder);
        _told = new List<string>();
        _service.Notice += _told.Add;
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    private void GoodFix() => _service.Link.SawTractorFix(roll: true, rtk: true);

    [Test]
    public void It_is_off_by_default_and_switches_on_with_a_good_fix()
    {
        Assert.That(new ConnectionConfig().ImplementSteerEnabled, Is.False, "off by default");
        GoodFix();
        Assert.That(_service.Set(true), Is.Null);
        Assert.That(_store.Connections.ImplementSteerEnabled, Is.True);
        Assert.That(_service.Link.Settings.On, Is.True);
        Assert.That(_service.Link.Settings.Chain, Is.Not.Null, "the chain is built from the profiles");
        Assert.That(_service.Link.Settings.Pair, Is.EqualTo("Puma+Drill 3m"));
    }

    [Test]
    public void It_is_refused_without_a_tractor_fix()
    {
        Assert.That(_service.Set(true), Does.Contain("No GPS fix"));
        Assert.That(_store.Connections.ImplementSteerEnabled, Is.False);
        Assert.That(_told, Has.Count.EqualTo(1));
    }

    [Test]
    public void It_is_refused_without_the_tractors_roll()
    {
        _service.Link.SawTractorFix(roll: false, rtk: true);
        Assert.That(_service.Set(true), Does.Contain("no roll"));
        Assert.That(_store.Connections.ImplementSteerEnabled, Is.False);
    }

    [Test]
    public void It_is_refused_without_RTK()
    {
        _service.Link.SawTractorFix(roll: true, rtk: false);
        Assert.That(_service.Set(true), Does.Contain("RTK"));
        Assert.That(_store.Connections.ImplementSteerEnabled, Is.False);
    }

    [Test]
    public void It_is_refused_with_Stanley_and_without_the_measures()
    {
        GoodFix();
        _store.Guidance.IsPurePursuit = false;
        Assert.That(_service.Set(true), Does.Contain("Pure Pursuit"));
        _store.Guidance.IsPurePursuit = true;
        _store.Connections.ImplementGpsAntennaBehindHitch = 0;
        Assert.That(_service.Set(true), Does.Contain("antenna"));
        Assert.That(_store.Connections.ImplementSteerEnabled, Is.False);
    }

    [Test]
    public void Neither_way_is_taken_with_AutoSteer_on()
    {
        GoodFix();
        _pipeline.IsAutoSteerEngaged.Returns(true);
        Assert.That(_service.Set(true), Does.Contain("AutoSteer off first"));
        Assert.That(_store.Connections.ImplementSteerEnabled, Is.False);
        _pipeline.IsAutoSteerEngaged.Returns(false);
        Assert.That(_service.Set(true), Is.Null);
        _pipeline.IsAutoSteerEngaged.Returns(true);
        Assert.That(_service.Set(false), Does.Contain("AutoSteer off first"));
        Assert.That(_store.Connections.ImplementSteerEnabled, Is.True, "the line steered never changes under the tractor");
    }

    [Test]
    public void Switching_Implement_GPS_off_unticks_the_steering_and_tells_nothing()
    {
        GoodFix();
        Assert.That(_service.Set(true), Is.Null);
        _told.Clear();
        _store.Connections.ImplementGpsEnabled = false;
        _service.Tick();
        Assert.That(_store.Connections.ImplementSteerEnabled, Is.False);
        Assert.That(_service.Link.Settings.On, Is.False, "the cycle is not asked to steer for the implement");
        Assert.That(_told, Is.Empty, "no warning");
        // on again: the steering stays off until the operator ticks it
        _store.Connections.ImplementGpsEnabled = true;
        _service.Tick();
        Assert.That(_store.Connections.ImplementSteerEnabled, Is.False);
    }

    [Test]
    public void Switching_Implement_GPS_off_with_AutoSteer_on_waits_for_AutoSteer_to_go_off()
    {
        GoodFix();
        Assert.That(_service.Set(true), Is.Null);
        _pipeline.IsAutoSteerEngaged.Returns(true);
        _store.Connections.ImplementGpsEnabled = false;
        _service.Tick();
        Assert.That(_store.Connections.ImplementSteerEnabled, Is.True, "never changed under the tractor");
        _pipeline.IsAutoSteerEngaged.Returns(false);
        _service.Tick();
        Assert.That(_store.Connections.ImplementSteerEnabled, Is.False);
    }

    [Test]
    public void A_setting_missing_is_said_to_the_cycle()
    {
        _store.Connections.ImplementGpsEnabled = false;
        _service.Start();
        Assert.That(_service.Link.Settings.WhyNot, Does.Contain("Implement GPS is off"));
        Assert.That(_service.Link.Settings.Chain, Is.Null);
    }

    [Test]
    public void A_measure_changed_builds_the_chain_again()
    {
        _service.Start();
        var before = _service.Link.Settings;
        _store.Tool.TrailingHitchLength = 5;
        _timers.Last!.Fire();
        Assert.That(_service.Link.Settings, Is.Not.SameAs(before));
        Assert.That(_service.Link.Settings.Chain!.Geometry.ToolToAxle, Is.EqualTo(5));
    }

    [Test]
    public void A_stop_is_told_once()
    {
        GoodFix();
        _service.Set(true);
        _told.Clear();
        _service.Link.ReportStop(new ImplementSteerStopReport(SteerStop.ImplementFixLost,
            SteerStops.Text(SteerStop.ImplementFixLost), "[Implement steer] stop"));
        _service.Tick();
        _service.Tick();
        Assert.That(_told, Is.EqualTo(new[] { SteerStops.Text(SteerStop.ImplementFixLost) }));
    }

    [Test]
    public void What_a_pair_learned_is_kept_for_the_next_day()
    {
        _service.Start();
        var learned = new MemoryGainState(0.6, new[] { 0.1, 0.2, 0.3 }, 7);
        _service.Link.Learned = ("Puma+Drill 3m", learned);
        _service.Stop();
        Assert.That(File.Exists(_service.FileFor("Puma+Drill 3m")), Is.True);

        // the next day: a new backend, the same folder
        var next = new ImplementSteerService(_store, new InlineUiDispatcher(), new ManualUiTimerFactory(), _pipeline, folder: _folder);
        next.Start();
        var got = next.Link.Settings.Learned;
        Assert.That(got, Is.Not.Null);
        Assert.That(got!.Gain, Is.EqualTo(0.6));
        Assert.That(got.Scores, Is.EqualTo(new[] { 0.1, 0.2, 0.3 }));
        Assert.That(got.Replays, Is.EqualTo(7));
    }

    [Test]
    public void Each_pair_has_its_own()
    {
        _service.Start();
        _service.Link.Learned = ("Puma+Drill 3m", new MemoryGainState(0.6, new[] { 0.1 }, 1));
        _store.ActiveToolProfileName = "Seeder";   // another tool: the first pair's saved as it goes
        _service.Tick();
        Assert.That(_service.Link.Settings.Pair, Is.EqualTo("Puma+Seeder"));
        Assert.That(_service.Link.Settings.Learned, Is.Null, "nothing learned for this pair yet");
        Assert.That(_service.Load("Puma+Drill 3m")!.Gain, Is.EqualTo(0.6));
    }

    [Test]
    public void What_the_simulator_learns_is_kept_apart_from_the_machine()
    {
        _service.Start();
        _service.Link.Learned = ("Puma+Drill 3m", new MemoryGainState(0.6, new[] { 0.1 }, 1));
        _pipeline.IsSimulatorEnabled.Returns(true);   // the simulator on: the field's lessons saved, the simulator's own used
        _service.Tick();
        Assert.That(_service.Link.Settings.Pair, Is.EqualTo("Puma+Drill 3m+simulator"));
        Assert.That(_service.Link.Settings.Learned, Is.Null, "the simulator starts from nothing, not from the field");

        _service.Link.Learned = ("Puma+Drill 3m+simulator", new MemoryGainState(2.5, new[] { 0.9 }, 3));
        _pipeline.IsSimulatorEnabled.Returns(false);  // back to the real receiver
        _service.Tick();
        Assert.That(_service.Link.Settings.Pair, Is.EqualTo("Puma+Drill 3m"));
        Assert.That(_service.Link.Settings.Learned!.Gain, Is.EqualTo(0.6), "the field's own, untouched by the simulator");
        Assert.That(_service.Load("Puma+Drill 3m+simulator")!.Gain, Is.EqualTo(2.5), "the simulator's kept in its own file");
    }

    [Test]
    public void No_profile_name_makes_the_simulators_file()
    {
        // a tool named to look like the simulator's part is written another way
        Assert.That(ImplementSteerService.PairName("Puma", "Drill 3m+simulator"),
            Is.Not.EqualTo(ImplementSteerService.SimulatorPairName(ImplementSteerService.PairName("Puma", "Drill 3m"))));
    }

    [Test]
    public void A_damaged_file_is_nothing_learned()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(_service.FileFor("Puma+Drill 3m"), "{ not json");
        Assert.That(_service.Load("Puma+Drill 3m"), Is.Null);
    }

    [Test]
    public void Two_pairs_never_share_a_file()
    {
        Assert.That(ImplementSteerService.PairName("A+B", "C"), Is.Not.EqualTo(ImplementSteerService.PairName("A", "B+C")));
        Assert.That(ImplementSteerService.PairName("A:B", "C"), Is.Not.EqualTo(ImplementSteerService.PairName("A_B", "C")));
        Assert.That(ImplementSteerService.PairName("a/../b", "c"), Does.Not.Contain("/"));
        Assert.That(ImplementSteerService.PairName("", "x"), Is.EqualTo("%+x"));
    }

    // ---- Reset implement learning (Tool › Type; T asked 17 Dec 2026) ----

    private void LearnedAndSaved(string pair, double gain)
    {
        _service.Link.Learned = (pair, new MemoryGainState(gain, new[] { 0.1, 0.2 }, 4));
        _service.Stop();
    }

    [Test]
    public void Reset_deletes_the_pairs_file_and_empties_what_the_cycle_holds()
    {
        GoodFix();
        _service.Start();
        Assert.That(_service.Set(true), Is.Null);
        LearnedAndSaved("Puma+Drill 3m", 0.9);
        Assert.That(File.Exists(_service.FileFor("Puma+Drill 3m")), Is.True);
        var next = new ImplementSteerService(_store, new InlineUiDispatcher(), new ManualUiTimerFactory(), _pipeline, folder: _folder);
        next.Start();
        Assert.That(next.Link.Settings.Learned, Is.Not.Null, "it was learned");
        int before = next.Link.Resets;

        Assert.That(next.ResetLearning(), Is.Null);
        Assert.That(File.Exists(next.FileFor("Puma+Drill 3m")), Is.False, "no backup is kept");
        Assert.That(next.Link.Settings.Learned, Is.Null);
        Assert.That(next.Link.Learned, Is.Null);
        Assert.That(next.Link.Resets, Is.EqualTo(before + 1), "the cycle is told to start again");
    }

    [Test]
    public void What_the_cycle_held_before_a_reset_is_not_written_back_over_it()
    {
        GoodFix();
        _service.Start();
        _service.Set(true);
        int seen = _service.Link.Resets;
        _service.ResetLearning();
        // a copy the cycle made just before the reset arrives after it
        Assert.That(_service.Link.TryKeepLearned("Puma+Drill 3m", new MemoryGainState(1.5, new[] { 0.3 }, 2), seen), Is.False);
        Assert.That(_service.Link.Learned, Is.Null);
        _service.Stop();
        Assert.That(File.Exists(_service.FileFor("Puma+Drill 3m")), Is.False, "nothing saved 30 seconds later");
        // one made by a cycle that started after it is kept
        Assert.That(_service.Link.TryKeepLearned("Puma+Drill 3m", new MemoryGainState(0.2, new[] { 0.3 }, 1), _service.Link.Resets), Is.True);
    }

    [Test]
    public void Reset_is_refused_with_AutoSteer_on_and_keeps_everything()
    {
        GoodFix();
        _service.Start();
        _service.Set(true);
        _service.Link.Learned = ("Puma+Drill 3m", new MemoryGainState(0.9, new[] { 0.1 }, 4));
        _service.Stop();
        _told.Clear();
        _pipeline.IsAutoSteerEngaged.Returns(true);
        Assert.That(_service.ResetLearning(), Does.Contain("AutoSteer off first"));
        Assert.That(File.Exists(_service.FileFor("Puma+Drill 3m")), Is.True);
        Assert.That(_service.Link.Resets, Is.EqualTo(0));
        Assert.That(_told, Has.Count.EqualTo(1), "the operator is told why");
    }

    [Test]
    public void Reset_is_refused_while_steering_for_the_implement_is_off()
    {
        Assert.That(_service.ResetLearning(), Does.Contain("not switched on"));
        Assert.That(_service.Link.Resets, Is.EqualTo(0));
    }

    [Test]
    public void Reset_clears_only_the_pair_in_use_and_never_the_simulators_or_another_implements()
    {
        GoodFix();
        _service.Start();
        _service.Set(true);
        _service.Link.Learned = ("Puma+Drill 3m", new MemoryGainState(0.9, new[] { 0.1 }, 4));
        _service.Stop();
        // other files in the same folder
        File.WriteAllText(_service.FileFor("Puma+Drill 3m+simulator"), "{}");
        File.WriteAllText(_service.FileFor("Puma+Boom 8m"), "{}");
        var next = new ImplementSteerService(_store, new InlineUiDispatcher(), new ManualUiTimerFactory(), _pipeline, folder: _folder);
        next.Start();
        Assert.That(next.ResetLearning(), Is.Null);
        Assert.That(File.Exists(next.FileFor("Puma+Drill 3m")), Is.False);
        Assert.That(File.Exists(next.FileFor("Puma+Drill 3m+simulator")), Is.True);
        Assert.That(File.Exists(next.FileFor("Puma+Boom 8m")), Is.True);
    }

    [Test]
    public void While_the_simulator_drives_reset_clears_the_simulators_file_only()
    {
        GoodFix();
        _pipeline.IsSimulatorEnabled.Returns(true);
        _service.Start();
        _service.Set(true);
        Directory.CreateDirectory(_folder);
        File.WriteAllText(_service.FileFor("Puma+Drill 3m"), "{}");
        File.WriteAllText(_service.FileFor("Puma+Drill 3m+simulator"), "{}");
        Assert.That(_service.ResetLearning(), Is.Null);
        Assert.That(File.Exists(_service.FileFor("Puma+Drill 3m+simulator")), Is.False);
        Assert.That(File.Exists(_service.FileFor("Puma+Drill 3m")), Is.True, "the field's own is kept");
    }
}
