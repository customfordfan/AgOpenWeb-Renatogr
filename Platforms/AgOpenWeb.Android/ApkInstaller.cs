// AgOpenWeb
// Copyright (C) 2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;

namespace AgOpenWeb.Android;

/// <summary>
/// Hands a downloaded AgOpenWeb app file to Android's own installer (fork only: the Android half of
/// "Check for updates", <c>UpdateService.ApkInstaller</c>). It opens an install session, copies the file in
/// and commits it; Android then asks the operator to tap Install (and, the first time, to allow this app
/// to install apps). The file was already checked against its fingerprint by the service, and Android
/// accepts it only when it is signed with the same key as the app installed. Updating the running app
/// ends its process, so the app opens again by itself only if the phone's installer is set to do so;
/// the operator opens it. Thread: called from the update job's thread; the session's answers arrive on
/// the main thread in <see cref="InstallResultReceiver"/>.
/// </summary>
internal static class ApkInstaller
{
    internal const string ResultAction = "com.agopenweb.android.UPDATE_RESULT";

    /// <summary>Opens the installer for the file. Returns "" when it was committed, else why not.</summary>
    public static string Install(Context context, string apkPath)
    {
        try
        {
            var installer = context.PackageManager?.PackageInstaller;
            if (installer is null) return "This phone has no app installer.";
            if (OperatingSystem.IsAndroidVersionAtLeast(26) && context.PackageManager!.CanRequestPackageInstalls() == false)
            {
                // Takes the operator to the switch "Allow from this source"; they press Update again after it.
                var settings = new Intent(global::Android.Provider.Settings.ActionManageUnknownAppSources,
                    global::Android.Net.Uri.Parse("package:" + context.PackageName));
                settings.AddFlags(ActivityFlags.NewTask);
                context.StartActivity(settings);
                return "Allow AgOpenWeb to install apps on the screen that just opened, then press Update again.";
            }

            var p = new PackageInstaller.SessionParams(PackageInstallMode.FullInstall);
            int id = installer.CreateSession(p);
            using (var session = installer.OpenSession(id))
            {
                long size = new FileInfo(apkPath).Length;
                using (var input = File.OpenRead(apkPath))
                using (var output = session.OpenWrite("agopenweb.apk", 0, size)!)
                {
                    input.CopyTo(output);
                    session.Fsync(output);
                }
                var intent = new Intent(ResultAction).SetPackage(context.PackageName);
                var flags = PendingIntentFlags.UpdateCurrent | (OperatingSystem.IsAndroidVersionAtLeast(31)
                    ? PendingIntentFlags.Mutable : 0);
                var pending = PendingIntent.GetBroadcast(context, id, intent, flags)!;
                session.Commit(pending.IntentSender);
            }
            return "";
        }
        catch (Exception ex) when (ex is IOException or Java.Lang.Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            return "The Android installer could not be opened: " + ex.Message;
        }
    }
}

/// <summary>Android's answer to the install session: when it needs the operator's tap, opens that screen.</summary>
[BroadcastReceiver(Enabled = true, Exported = false)]
[IntentFilter(new[] { ApkInstaller.ResultAction })]
internal sealed class InstallResultReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null || intent is null) return;
        var status = (PackageInstallStatus)intent.GetIntExtra(PackageInstaller.ExtraStatus, -1);
        if (status == PackageInstallStatus.PendingUserAction)
        {
            #pragma warning disable CA1422 // the typed overload exists only from Android 13; the old one still works there
            var confirm = intent.GetParcelableExtra(Intent.ExtraIntent) as Intent;
#pragma warning restore CA1422
            if (confirm is null) return;
            confirm.AddFlags(ActivityFlags.NewTask);
            context.StartActivity(confirm);
        }
        else if (status != PackageInstallStatus.Success)
        {
            var why = intent.GetStringExtra(PackageInstaller.ExtraStatusMessage) ?? status.ToString();
            Console.WriteLine($"[android-update] install did not finish: {why}");
        }
    }
}
