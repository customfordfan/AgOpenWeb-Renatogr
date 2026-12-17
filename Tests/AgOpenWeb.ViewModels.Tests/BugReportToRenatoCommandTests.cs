// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.IO.Compression;
using AgOpenWeb.Models;
using AgOpenWeb.Models.Configuration;
using AgOpenWeb.Models.State;
using AgOpenWeb.RemoteServer;
using AgOpenWeb.RemoteWiring;
using AgOpenWeb.Services;
using AgOpenWeb.Services.Extras;
using AgOpenWeb.Services.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// Fork only: a screen's Send Report goes to Renato's version's own service (<c>app.bugReport.sendFork</c>), with
/// Fork Extras › <i>Bug report</i> on or off, and never to the official maintainers' service, which takes reports only
/// from builds of the official repository (Chris, 17 Dec 2026): <c>app.bugReport.send</c> (a page from before, which
/// offered them) is refused and nothing is queued. The commands go in by the handler the wiring registers on the web
/// server (<c>RemoteServerWiring.Wire</c>), on the backend the heads build, as a screen's do. Renato's service is
/// pointed at a port where nothing listens (<c>AGOPENWEB_FORK_BUGREPORT_URL</c>): a test never sends a report to it.
/// The page is <c>BugReportPanelPageTests</c> (RemoteServer), the outbox's refusal <c>OfficialReportRefusalTests</c>.
/// </summary>
[TestFixture, NonParallelizable] // the backend's state lease sets the statics (ConfigurationStore.Instance), BugReportRemote
public class BugReportToRenatoCommandTests
{
    private const string NowhereUrl = "http://127.0.0.1:9/v1/reports"; // the discard port: refused at once
    private string _dataRoot = null!;
    private string? _dataRootBefore, _forkUrlBefore;
    private ServiceProvider _sp = null!;
    private IUiDispatcher _host = null!;
    private Action<string, string> _handler = null!;

    [SetUp]
    public void SetUp()
    {
        _dataRootBefore = Environment.GetEnvironmentVariable(AppDataRoot.EnvVar);
        _forkUrlBefore = Environment.GetEnvironmentVariable("AGOPENWEB_FORK_BUGREPORT_URL");
        _dataRoot = Path.Combine(Path.GetTempPath(), "aow-report-renato-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dataRoot);
        Environment.SetEnvironmentVariable(AppDataRoot.EnvVar, _dataRoot); // not the developer's own settings or reports
        Environment.SetEnvironmentVariable("AGOPENWEB_FORK_BUGREPORT_URL", NowhereUrl);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddBackendServices();
        // What each head registers of its own.
        services.AddSingleton<ILocalNetworkInfoProvider, SystemLocalNetworkInfoProvider>();
        services.AddSingleton<AgOpenWeb.Services.Network.INetworkWatcher, AgOpenWeb.Services.Network.NetworkWatcher>();
        services.AddSingleton<IBatteryService, AgOpenWeb.Services.Battery.NullBatteryService>();
        _sp = services.BuildServiceProvider();
        _sp.GetRequiredService<ISettingsService>().Load();
        _sp.GetRequiredService<IConfigurationService>().LoadAppSettings();
        _sp.GetRequiredService<IPersistentStateService>().Load();
        WebBackend.WireCrossServices(_sp);
        _host = _sp.GetRequiredService<IUiDispatcher>();

        var server = new RemoteServerHost();
        OnHost(() => RemoteServerWiring.Wire(server, _sp.GetRequiredService<MainViewModel>(), _sp,
            _sp.GetRequiredService<IConfigurationService>(), Substitute.For<IBoundaryImageryCapture>()));
        // What the hub is given at the server's start (RemoteServerHost.StartAsync), read here as the server is not
        // started (its port stays shut).
        _handler = (Action<string, string>)typeof(RemoteServerHost)
            .GetField("_commandHandler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(server)!;
    }

    [TearDown]
    public void TearDown()
    {
        BugReportRemote.Stop();
        AgShareRemote.Ui = null;
        _sp.Dispose();
        Environment.SetEnvironmentVariable(AppDataRoot.EnvVar, _dataRootBefore);
        Environment.SetEnvironmentVariable("AGOPENWEB_FORK_BUGREPORT_URL", _forkUrlBefore);
        try { Directory.Delete(_dataRoot, true); } catch { }
        ConfigurationStore.SetInstance(new ConfigurationStore());
    }

    private void OnHost(Action a) => Assert.That(_host.InvokeAsync(a).Wait(TimeSpan.FromSeconds(10)), Is.True, "the host loop answers");

    // A command as a screen's: handed to the wiring's handler, which posts it to the host loop; then the host loop's
    // next turn, so what the command did is done.
    private void Send(string cmd, string arg)
    {
        _handler(cmd, arg);
        OnHost(() => { });
    }

    private string Status()
    {
        string status = "";
        OnHost(() => status = _sp.GetRequiredService<ApplicationState>().BugReportSendStatus);
        return status;
    }

    // A report as Create leaves it in the reports folder (the outbox reads only that folder).
    private string Report()
    {
        Directory.CreateDirectory(BugReportRemote.ReportsDirectory);
        Assert.That(BugReportRemote.ReportsDirectory, Does.StartWith(_dataRoot), "the test's own data folder");
        const string name = "bugreport_test_20261217_120000.zip";
        using (var z = ZipFile.Open(Path.Combine(BugReportRemote.ReportsDirectory, name), ZipArchiveMode.Create))
        using (var w = new StreamWriter(z.CreateEntry("system_info.txt").Open()))
            w.Write("Build Info: test\n");
        return name;
    }

    private string[] Queued()
    {
        var dir = Path.Combine(BugReportRemote.ReportsDirectory, "outbox");
        return Directory.Exists(dir) ? Directory.GetFiles(dir, "*.json").Select(File.ReadAllText).ToArray() : [];
    }

    [TestCase(true, TestName = "Send_Report_goes_to_Renatos_service_with_the_bug_report_extra_on")]
    [TestCase(false, TestName = "Send_Report_goes_to_Renatos_service_with_the_bug_report_extra_off")]
    public void Send_Report_goes_to_Renatos_service(bool extraOn)
    {
        if (!extraOn) Send("extras.set", "bugReport|0");
        var extras = _sp.GetRequiredService<ForkExtrasService>();
        Assert.That(extras.IsOn(ForkExtra.BugReport), Is.EqualTo(extraOn), "the extra as the test wants it");
        var zip = Report();

        Send("app.bugReport.sendFork", zip + "\trenatorgr\t\t\t"); // as the page sends it, no title or description

        Assert.Multiple(() =>
        {
            Assert.That(Status(), Is.AnyOf("sending", "queued"), "taken, not refused");
            var queued = Queued();
            Assert.That(queued, Has.Length.EqualTo(1));
            Assert.That(queued.FirstOrDefault(), Does.Contain(NowhereUrl), "to Renato's service, kept for a retry too");
        });
    }

    [Test]
    public void The_official_maintainers_send_from_a_page_from_before_is_refused_and_nothing_is_queued()
    {
        var zip = Report();

        Send("app.bugReport.send", zip + "\trenatorgr\t\tA title long enough for it\tA description long enough for the official service.");

        Assert.Multiple(() =>
        {
            Assert.That(Status(), Is.EqualTo("rejected|" + BugReportRemote.NotForOfficial));
            Assert.That(Queued(), Is.Empty, "sent nowhere");
        });
    }
}
