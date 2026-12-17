// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models.Configuration;
using AgOpenWeb.RemoteWiring;
using AgOpenWeb.Services;
using AgOpenWeb.Services.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// The container the heads build: <see cref="BackendServices.AddBackendServices"/> with what a
/// head adds of its own (here stand-ins), the real graph that every other view model test
/// replaces with a builder of stand-ins. Each registration resolves, the view model is built
/// from it once, and <see cref="WebBackend.WireCrossServices"/> runs on it. Nothing is started
/// (that opens the UDP port).
/// </summary>
[TestFixture]
[NonParallelizable] // the backend's state lease sets the statics (ConfigurationStore.Instance)
public class BackendServicesTests
{
    private string _dataRoot = null!;
    private string? _dataRootBefore;

    [SetUp]
    public void SetUp()
    {
        _dataRootBefore = Environment.GetEnvironmentVariable(AppDataRoot.EnvVar);
        _dataRoot = Path.Combine(Path.GetTempPath(), "aow-backend-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dataRoot);
        Environment.SetEnvironmentVariable(AppDataRoot.EnvVar, _dataRoot); // not the developer's own settings
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(AppDataRoot.EnvVar, _dataRootBefore);
        try { Directory.Delete(_dataRoot, true); } catch { }
        ConfigurationStore.SetInstance(new ConfigurationStore());
    }

    private static ServiceProvider Build()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddBackendServices();
        // What each head registers of its own.
        services.AddSingleton<ILocalNetworkInfoProvider, SystemLocalNetworkInfoProvider>();
        services.AddSingleton<AgOpenWeb.Services.Network.INetworkWatcher, AgOpenWeb.Services.Network.NetworkWatcher>();
        services.AddSingleton<IBatteryService, AgOpenWeb.Services.Battery.NullBatteryService>();
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    [Test]
    public void Every_shared_registration_resolves()
    {
        var shared = new ServiceCollection().AddBackendServices();
        using var sp = Build();
        // Fork: the U-turn planner is registered always and is none with it switched off, as here (its own test, below).
        foreach (var d in shared.Where(d => !d.ServiceType.ContainsGenericParameters
                     && d.ServiceType != typeof(AgOpenWeb.Services.YouTurn.TurnPlannerService)))
            Assert.That(sp.GetService(d.ServiceType), Is.Not.Null, d.ServiceType.FullName);
    }

    [Test]
    public void The_view_model_is_built_once_from_the_real_services()
    {
        using var sp = Build();
        sp.GetRequiredService<ISettingsService>().Load();
        sp.GetRequiredService<IConfigurationService>().LoadAppSettings();
        sp.GetRequiredService<IPersistentStateService>().Load();
        WebBackend.WireCrossServices(sp);

        var vm = sp.GetRequiredService<MainViewModel>();
        Assert.That(sp.GetRequiredService<MainViewModel>(), Is.SameAs(vm), "one view model per backend");
        Assert.That(vm.State, Is.SameAs(sp.GetRequiredService<AgOpenWeb.Models.State.ApplicationState>()),
            "the view model shows the backend's state");
    }

    /// <summary>
    /// Fork: <i>Sections and painting where it really is</i>. The control tick the container makes is given the
    /// implement's turn registered in the container (an optional parameter of its constructor), the same one the implement
    /// GPS service sets: given none, the tick would place the sections by the model whatever the option says (Sourcery on
    /// fork #654).
    /// </summary>
    [Test]
    public void The_control_tick_places_the_sections_by_the_turn_the_implement_GPS_service_sets()
    {
        using var sp = Build();
        var registered = sp.GetRequiredService<AgOpenWeb.Services.Implement.ImplementSectionHeading>();
        Assert.Multiple(() =>
        {
            Assert.That(sp.GetRequiredService<AgOpenWeb.Services.Pipeline.ControlTick>().ImplementHeading, Is.SameAs(registered),
                "the tick's");
            Assert.That(sp.GetRequiredService<AgOpenWeb.Services.Implement.ImplementGpsService>().SectionHeading,
                Is.SameAs(registered), "the service's");
        });
    }

    /// <summary>
    /// Fork: Fork Extras › U-turns by the search planner is read from the settings when the pipeline is made, so the
    /// pipeline (and the Fork Extras service, for the Hello frame's old-method bit) get the planner only with it on then.
    /// </summary>
    [TestCase(true, TestName = "The pipeline is made with the U-turn planner, as by default")]
    [TestCase(false, TestName = "The pipeline is made with no U-turn planner, switched off in the saved settings")]
    public void The_pipeline_gets_the_U_turn_planner_only_with_its_extra_on_when_it_is_made(bool extraOn)
    {
        string? featuresBefore = Environment.GetEnvironmentVariable(AgOpenWeb.Models.FeatureSwitches.EnvironmentVariable);
        var enabledBefore = AgOpenWeb.Models.FeatureSwitches.Enabled;
        Environment.SetEnvironmentVariable(AgOpenWeb.Models.FeatureSwitches.EnvironmentVariable, null);
        try
        {
            using var sp = Build();
            sp.GetRequiredService<ISettingsService>().Load();
            sp.GetRequiredService<IConfigurationService>().LoadAppSettings();
            var store = sp.GetRequiredService<ConfigurationStore>();
            if (!extraOn) store.ForkExtras.Off |= AgOpenWeb.Models.ForkExtra.UTurnPlanner; // as the settings file had it
            WebBackend.WireCrossServices(sp);

            var pipeline = sp.GetRequiredService<IGpsPipelineService>();
            var link = pipeline.GetType().GetProperty("PlannerLink",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(pipeline);
            store.ForkExtras.Off ^= AgOpenWeb.Models.ForkExtra.UTurnPlanner; // switched after: the next start's

            // The Fork Extras service the container makes, started on the host loop as the backend starts it: the
            // Hello frame's old-method bit is the pipeline's planner, not the choice switched since.
            var extras = sp.GetRequiredService<AgOpenWeb.Services.Extras.ForkExtrasService>();
            bool helloPlanner = false;
            Assert.That(sp.GetRequiredService<IUiDispatcher>().InvokeAsync(() =>
            {
                extras.Start();
                helloPlanner = AgOpenWeb.Models.FeatureSwitches.UTurnPlanner;
                extras.Stop();
            }).Wait(TimeSpan.FromSeconds(10)), Is.True, "the host loop ran the start");
            Assert.Multiple(() =>
            {
                Assert.That(link is not null, Is.EqualTo(extraOn), "the pipeline plans with the planner");
                Assert.That(sp.GetService<AgOpenWeb.Services.YouTurn.TurnPlannerService>() is not null, Is.EqualTo(extraOn),
                    "the one given to the Fork Extras service, for the Hello frame");
                Assert.That(helloPlanner, Is.EqualTo(extraOn), "the Hello frame's old-method bit says what the pipeline runs");
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable(AgOpenWeb.Models.FeatureSwitches.EnvironmentVariable, featuresBefore);
            AgOpenWeb.Models.FeatureSwitches.Enabled = enabledBefore;
        }
    }
}
