// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Calibration;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.GPS;
using AgOpenWeb.RemoteWiring;
using AgOpenWeb.Services.AutoSteer;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// The Tractor Roll Zero card's commands through the wiring (fork only; a tester asked for the roll zero by turning round
/// in Tools › Roll Correction and Vehicle › Roll too, 12 Dec 2026): <c>roll.turnRound|watch|close|start|second|cancel</c>
/// to the service, Roll Correction's <i>Zero Roll</i> and Vehicle's <i>Zero Now</i> waiting for a run under way, and their
/// calibration record. The run itself is <c>TractorRollTurnZeroTests</c> (Services), the page
/// <c>TractorRollTurnCardTests</c> (RemoteServer).
/// </summary>
[TestFixture, NonParallelizable] // ConfigurationStore is a singleton.
public class TractorRollZeroCardWiringTests
{
    private ConfigurationStore _store = null!;
    private TractorRollTurnZeroService _service = null!;

    private sealed class OneTimerFactory : IUiTimerFactory
    {
        public IUiTimer Create() => new ManualUiTimer();
    }

    [SetUp]
    public void SetUp()
    {
        _store = new ConfigurationStore();
        ConfigurationStore.SetInstance(_store);
        _store.ActiveVehicleProfileName = "Maxxum 135";
        var config = Substitute.For<IConfigurationService>();
        config.Store.Returns(_store);
        _service = new TractorRollTurnZeroService(Substitute.For<IGpsService>(), _store, new InlineUiDispatcher(),
            new OneTimerFactory(), NullLogger<TractorRollTurnZeroService>.Instance, config);
        _service.Start();
    }

    [TearDown]
    public void TearDown() => _service.Stop(TimeSpan.FromSeconds(1));

    [Test]
    public void The_card_s_commands_reach_the_service_and_Zero_Now_waits_while_a_run_is_under_way()
    {
        Assert.Multiple(() =>
        {
            Assert.That(RemoteServerWiring.ApplyTractorRollTurnCommand(null, "start"), Is.Null,
                "a backend without the service takes nothing");
            Assert.That(RemoteServerWiring.ZeroRollWaitsForTurnRound(null, out var noSay), Is.False);
            Assert.That(noSay, Is.Null);
        });

        Assert.That(RemoteServerWiring.ApplyTractorRollTurnCommand(_service, "start"),
            Is.EqualTo("Open the Tractor Roll Zero card to zero by turning round."), "not started with the card not open");
        Assert.That(RemoteServerWiring.ZeroRollWaitsForTurnRound(_service, out var say), Is.False, "nothing under way");
        Assert.That(say, Is.Null);

        Assert.That(RemoteServerWiring.ApplyTractorRollTurnCommand(_service, "watch"), Is.Null);
        Assert.That(RemoteServerWiring.ApplyTractorRollTurnCommand(_service, "start"), Does.StartWith("Measuring the first way"));
        Assert.Multiple(() =>
        {
            Assert.That(_service.UnderWay, Is.True);
            Assert.That(_service.View.Place, Is.EqualTo(TractorRollTurnPlace.RollCard), "started on the card");
            Assert.That(RemoteServerWiring.ZeroRollWaitsForTurnRound(_service, out say), Is.True,
                "Zero Roll / Zero Now is not put over a run under way");
            Assert.That(say, Is.EqualTo("Zero by turning round is under way: Cancel it first."));
            var dto = RemoteServerWiring.TractorRollTurnDtoOf(_service.View);
            Assert.That((dto.Place, dto.Step), Is.EqualTo(((byte)TractorRollTurnPlace.RollCard, (byte)RollTurnStep.FirstWay)));
        });

        Assert.That(RemoteServerWiring.ApplyTractorRollTurnCommand(_service, "second"), Is.Null, "not waiting for it");
        Assert.That(RemoteServerWiring.ApplyTractorRollTurnCommand(_service, "cancel"), Is.Null);
        Assert.That(_service.UnderWay, Is.False);
        Assert.That(RemoteServerWiring.ZeroRollWaitsForTurnRound(_service, out say), Is.False);

        Assert.That(RemoteServerWiring.ApplyTractorRollTurnCommand(_service, "start"), Does.StartWith("Measuring the first way"));
        Assert.That(RemoteServerWiring.ApplyTractorRollTurnCommand(_service, "close"), Is.Null);
        Assert.That(_service.UnderWay, Is.False, "closing the card stops a run started on it");
        Assert.That(_store.Ahrs.RollZero, Is.EqualTo(0), "and keeps no zero");
    }

    [Test]
    public void Zero_Now_keeps_every_value_it_measured()
    {
        var record = RemoteServerWiring.ZeroNowRecord(1.234, -1.1, 0.134, true);
        Assert.Multiple(() =>
        {
            Assert.That(record.Kind, Is.EqualTo(CalibrationKinds.RollZero));
            Assert.That(record.Outcome, Is.EqualTo(CalibrationOutcomes.Set));
            Assert.That(record.Summary, Is.EqualTo("Level set by Zero Now: the roll read 1.23°, Roll zero -1.10 -> 0.13."));
            Assert.That(record.Values["rollReadDeg"], Is.EqualTo(1.234));
            Assert.That(record.Values["rollZeroBefore"], Is.EqualTo(-1.1));
            Assert.That(record.Values["rollZero"], Is.EqualTo(0.134));
            Assert.That(record.Values["invertRoll"], Is.EqualTo(1), "Invert roll on");
        });
    }
}
