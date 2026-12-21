using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Text;
using System.Threading;

namespace BlitzAdblock {
    internal static class Launcher {
        // Hosts on shared CDNs are listed individually. The observed CloudFront
        // distribution serves the Blitz Prebid bootstrap and wrapper.
        internal static readonly string[] AdHosts = {
            "dn0qt3r0xannq.cloudfront.net", "imasdk.googleapis.com",
            "aditude.io", "doubleclick.net", "googlesyndication.com",
            "smartadserver.com", "amazon-adsystem.com", "primis.tech",
            "monetize-static.viralize.tv", "prebid.cloud"
        };

        internal static string HostRules() {
            var maps = new List<string>();
            foreach (string host in AdHosts) {
                maps.Add("MAP " + host + " ~NOTFOUND");
                maps.Add("MAP *." + host + " ~NOTFOUND");
            }
            return string.Join(", ", maps);
        }

        internal static void Run(string exe, bool startup, bool shortcut) {
            string kept = startup ? "--autostart" : "";
            bool attached;
            // Two helpers must not both decide to replace the same session.
            using (var gate = new Mutex(false, @"Local\BlitzAdblock-Launch")) {
                try { gate.WaitOne(); } catch (AbandonedMutexException) { }
                bool held = true;
                Action release = () => { if (held) { held = false; gate.ReleaseMutex(); } };
                try {
                    int pid;
                    string arguments;
                    var state = Takeover.Inspect(exe, out pid, out arguments);
                    if (state != Takeover.State.None) {
                        if (!shortcut) throw new IOException("Exit Blitz from its tray menu first, then start Blitz (Adblock).");
                        // Blitz got ahead of the patch: replace that session with a filtered one.
                        if (state != Takeover.State.Standard || !Takeover.Stop(pid)) {
                            if (!startup) Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
                            return;
                        }
                        if (arguments.Length > 0) kept = arguments;
                    }
                    attached = Session(exe, kept, release);
                } finally { release(); }
            }
            if (shortcut) Takeover.StartWatcher(exe, attached);
            else if (!attached) throw new IOException("Blitz closed before the desktop filter could attach.");
        }

        static bool Session(string exe, string kept, Action started) {
            using (var send = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable))
            using (var receive = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable)) {
                var info = new ProcessStartInfo(exe) {
                    WorkingDirectory = Path.GetDirectoryName(exe),
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                    Arguments = (kept.Length > 0 ? kept + " " : "") + "--remote-debugging-pipe --remote-debugging-io-pipes=" +
                        send.GetClientHandleAsString() + "," + receive.GetClientHandleAsString() +
                        " --host-resolver-rules=\"" + HostRules() + "\""
                };
                using (var blitz = Process.Start(info)) {
                    started();
                    send.DisposeLocalCopyOfClientHandle();
                    receive.DisposeLocalCopyOfClientHandle();
                    // Drain the child's ordinary output without storing account or game data.
                    blitz.BeginOutputReadLine();
                    blitz.BeginErrorReadLine();
                    string css;
                    using (var r = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("filter.css"), Encoding.UTF8))
                        css = r.ReadToEnd();
                    var filter = new StyleSession(send, receive, css);
                    try { filter.Run(); }
                    catch (IOException) {
                        // A write can fail while Blitz is closing; anything else is a real error.
                        if (!blitz.WaitForExit(5000)) throw;
                    }
                    blitz.WaitForExit(10000);
                    return filter.Applied;
                }
            }
        }
    }
}
