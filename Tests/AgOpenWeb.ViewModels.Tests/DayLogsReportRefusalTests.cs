// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using AgOpenWeb.RemoteWiring;
using AgOpenWeb.Services.BugReport;
using AgOpenWeb.Services.Logging;
using NUnit.Framework;

namespace AgOpenWeb.ViewModels.Tests;

/// <summary>
/// Fork only: a report holding any of the whole day's logs never goes to the official maintainers' service, a copy
/// that failed part way too (it has the files it had copied and no <c>ranges.txt</c>; Sourcery on fork #645), and
/// only the screen in control makes or sends a report.
/// </summary>
[TestFixture]
public class DayLogsReportRefusalTests
{
    private string _dir = null!;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "daylogs-refusal-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private string Zip(string name, params string[] entries)
    {
        using var z = ZipFile.Open(Path.Combine(_dir, name), ZipArchiveMode.Create);
        foreach (var e in entries)
            using (var w = new StreamWriter(z.CreateEntry(e).Open())) w.Write("x\n");
        return name;
    }

    [Test]
    public void A_report_with_any_day_log_file_is_not_for_the_official_service()
    {
        Assert.Multiple(() =>
        {
            Assert.That(BugReportRemote.WhyNotOfficial(_dir, Zip("plain.zip", "system_info.txt", "logs.txt")), Is.Null);
            Assert.That(BugReportRemote.WhyNotOfficial(_dir, Zip("whole.zip", "logs.txt", DayLogService.ReportFolder + "gps_2026-12-07.csv",
                DayLogService.RangesEntry)), Does.Contain("whole day's logs"));
            Assert.That(BugReportRemote.WhyNotOfficial(_dir, Zip("part.zip", "logs.txt", DayLogService.ReportFolder + "gps_2026-12-07.csv",
                "more_parts_error.txt")), Does.Contain("whole day's logs"), "a copy that failed part way: no ranges.txt");
        });
    }

    [Test]
    public void A_report_that_cannot_be_read_is_not_sent_to_the_official_service()
    {
        File.WriteAllText(Path.Combine(_dir, "broken.zip"), "not a zip");
        Assert.That(BugReportRemote.WhyNotOfficial(_dir, "broken.zip"), Does.StartWith("The report could not be read"));
    }

    private sealed class CountingService : HttpMessageHandler
    {
        public int Posts;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Posts);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent("{}") });
        }
    }

    [Test]
    public async Task A_report_with_day_logs_queued_for_the_official_service_before_the_check_is_not_sent_there()
    {   // Sourcery on fork #646: queued by a build with #645 and not its fixes, it went at the next start or retry
        string zip = Zip("queued.zip", "logs.txt", DayLogService.ReportFolder + "log_2026-12-07.txt");
        using var service = new CountingService();
        new BugReportOutbox(_dir, service).Enqueue(zip, new BugReportMeta("t", "d", "", "en"));
        var outbox = new BugReportOutbox(_dir, service, whyNotToOwnService: BugReportRemote.WhyNotOfficialAt);
        var results = await outbox.SendDueAsync();
        Assert.That(service.Posts, Is.Zero);
        Assert.That(results, Has.Count.EqualTo(1));
        Assert.That(results[0].Result.Outcome, Is.EqualTo(BugReportOutcome.Rejected));
        Assert.That(results[0].Result.Message, Does.Contain("whole day's logs"));
        Assert.That(outbox.Pending, Is.Zero);
    }

    [Test]
    public void Only_the_screen_in_control_makes_or_sends_a_report()
    {
        foreach (var id in new[] { "app.bugReport", "app.bugReport.send", "app.bugReport.sendFork" })
            Assert.That(RemoteServerWiring.ObserverIds, Does.Not.Contain(id), id);
    }
}
