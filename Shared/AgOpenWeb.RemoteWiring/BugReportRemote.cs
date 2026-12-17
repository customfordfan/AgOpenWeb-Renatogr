// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

// Send Report in the Bug Report panel: queues the dump in the BugReportOutbox and keeps the
// outbox moving, at start (reports left from last time) and on every network check (the
// NetworkWatcher's heartbeat, and at once when the network comes back). The panel
// shows the latest report's state from ApplicationState.BugReportSendStatus, a code the
// client words: "sending", "queued", "sent|<issue>|<url>", "accepted", "rejected|<message>".

using System;
using System.IO;
using System.Threading.Tasks;
using AgOpenWeb.Models.State;
using AgOpenWeb.Services;
using AgOpenWeb.Services.BugReport;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Network;

namespace AgOpenWeb.RemoteWiring;

internal static class BugReportRemote
{
    private static BugReportOutbox? _outbox;
    private static ApplicationState? _state;
    private static IUiDispatcher? _ui;
    private static string? _current; // the zip the panel is showing

    internal static string ReportsDirectory => Path.Combine(AppDataRoot.Documents, "BugReports");

    /// <summary>Fork only: told the path of each report the service took, on the outbox's task (the whole day's logs
    /// move on past what it held, <c>DayLogService.MarkSent</c>). Set by the wiring with the backend, let go with it.</summary>
    internal static Action<string>? ReportSent;

    /// <summary>
    /// Fork only: Renato's version's own bug report service (Tools/bugreport-worker, src/fork-reports.js,
    /// deployed to his Cloudflare account by .github/workflows/fork-bugreport-deploy.yml). The panel's
    /// "Renato (this version)" sends there: an issue on renatorgr/AgOpenWeb, the dump kept in a private
    /// repository. AGOPENWEB_FORK_BUGREPORT_URL points a test run at a local `wrangler dev`.
    /// </summary>
    internal static Uri ForkEndpoint =>
        Uri.TryCreate(Environment.GetEnvironmentVariable("AGOPENWEB_FORK_BUGREPORT_URL"), UriKind.Absolute, out var u)
            ? u : DefaultForkEndpoint;

    internal static readonly Uri DefaultForkEndpoint = new("https://agopenweb-fork-reports.renatorgr.workers.dev/v1/reports");

    /// <summary>The backend stopped: let go of it. The next backend in this process (Android)
    /// starts the outbox again with its own state.</summary>
    public static void Stop()
    {
        _outbox = null;
        _state = null;
        _ui = null;
        _current = null;
        ReportSent = null;
    }

    /// <summary>Once per backend, from RemoteServerWiring.Wire.</summary>
    public static void Start(ApplicationState state, IUiDispatcher ui, INetworkWatcher? network)
    {
        if (_outbox != null) return;
        _state = state;
        _ui = ui;
        // AGOPENWEB_BUGREPORT_URL points a test run at a local `wrangler dev`.
        var url = Environment.GetEnvironmentVariable("AGOPENWEB_BUGREPORT_URL");
        // Fork only: asked before every try at the official service too, so a report an earlier build queued for it
        // with some of the day's logs in it is not sent there either.
        _outbox = new BugReportOutbox(ReportsDirectory,
            endpoint: Uri.TryCreate(url, UriKind.Absolute, out var u) ? u : null,
            whyNotToOwnService: WhyNotOfficialAt);
        network?.Subscribe(NetworkStage.Uploads, reason => Kick(reason == NetworkCheckReason.AddressChanged));
        Kick();
    }

    /// <summary>arg = zip name \t GitHub user \t email \t title \t description. <paramref name="endpoint"/>:
    /// another service than the outbox's (fork only, <see cref="ForkEndpoint"/>).</summary>
    public static void Send(string arg, string language, Uri? endpoint = null)
    {
        if (_outbox == null || _state == null) return;
        var a = arg.Split('\t');
        var zip = a.Length > 0 ? a[0] : "";
        if (endpoint == null && WhyNotOfficial(zip) is { } why)
        {   // fork only: the whole day's logs are for Renato's version's own service, never the official maintainers'
            _state.BugReportSendStatus = "rejected|" + why;
            return;
        }
        try
        {
            _outbox.Enqueue(zip, new BugReportMeta(
                Title: a.Length > 3 ? a[3] : "",
                Description: a.Length > 4 ? string.Join("\t", a, 4, a.Length - 4) : "",
                GitHub: a.Length > 1 ? a[1].Trim() : "",
                Language: language,
                Email: a.Length > 2 ? a[2].Trim() : ""), endpoint);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _state.BugReportSendStatus = "rejected|" + ex.Message;
            return;
        }
        _current = zip;
        _state.BugReportSendStatus = "sending";
        Kick();
    }

    // Why a report may not go to the official maintainers (fork only), or null: it holds some of the day's logs
    // (any entry under day_logs/, not only a whole copy with its ranges: a copy that failed part way leaves the files
    // it had copied), or it can't be read to say it does not.
    internal static string? WhyNotOfficial(string zip) => WhyNotOfficial(ReportsDirectory, zip);

    /// <summary>The same, by the report's path: what the outbox asks before each try at the official service.</summary>
    internal static string? WhyNotOfficialAt(string zipPath) =>
        WhyNotOfficial(Path.GetDirectoryName(zipPath) ?? "", Path.GetFileName(zipPath));

    internal static string? WhyNotOfficial(string directory, string zip)
    {
        if (zip != Path.GetFileName(zip)) return null; // the outbox refuses a name that is not a file in the folder
        try
        {
            using var archive = System.IO.Compression.ZipFile.OpenRead(Path.Combine(directory, zip));
            foreach (var entry in archive.Entries)
                if (entry.FullName.Replace('\\', '/').StartsWith(AgOpenWeb.Services.Logging.DayLogService.ReportFolder,
                        StringComparison.OrdinalIgnoreCase))
                    return "This report holds the whole day's logs for Renato. Create it again to send it to the official maintainers.";
            return null;
        }
        catch (FileNotFoundException) { return null; } // the outbox says the report is gone
        catch (DirectoryNotFoundException) { return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return "The report could not be read: " + ex.Message;
        }
    }

    /// <summary>A new dump replaces the one the panel shows; its send state starts empty.</summary>
    public static void NewReport(string? zipPath)
    {
        _current = zipPath == null ? null : Path.GetFileName(zipPath);
        if (_state != null) _state.BugReportSendStatus = "";
    }

    private static void Kick(bool networkChanged = false)
    {
        var outbox = _outbox;
        if (outbox == null) return;
        // Taken now: a backend stopped while a send is on its way lets go of the hook, and the report it sent must
        // still move the day's logs on past what it held (the same files; MarkSent only moves forward).
        var reportSent = ReportSent;
        _ = Task.Run(async () =>
        {
            try
            {
                foreach (var (zip, r) in await outbox.SendDueAsync(networkChanged: networkChanged).ConfigureAwait(false))
                {
                    if (r.Outcome == BugReportOutcome.Sent && (ReportSent ?? reportSent) is { } sent)
                    {
                        try { sent(Path.Combine(ReportsDirectory, zip)); }
                        catch (Exception) { /* the day's logs send it again with the next report */ }
                    }
                    if (zip != _current) continue;
                    var status = r.Outcome switch
                    {
                        BugReportOutcome.Sent when r.Issue is int n => $"sent|{n}|{r.Url}",
                        BugReportOutcome.Sent => "accepted",
                        BugReportOutcome.Retry => "queued",
                        _ => "rejected|" + r.Message,
                    };
                    _ui?.Post(() => { if (_state != null && zip == _current) _state.BugReportSendStatus = status; });
                }
            }
            catch (Exception) { /* next tick tries again */ }
        });
    }
}
