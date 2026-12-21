using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;

namespace BlitzAdblock {
    // Blitz restarts itself without the patch's arguments after an update.
    // A short-lived watcher notices that and hands the session back to the helper.
    internal static class Takeover {
        internal enum State { None, Patched, Standard, Unknown }

        static readonly string watchers = Path.Combine(Path.GetTempPath(), "BlitzAdblock");
        static readonly TimeSpan grace = TimeSpan.FromSeconds(15);
        static readonly TimeSpan limit = TimeSpan.FromMinutes(10);

        // Finds the main Blitz process. Unknown means that it cannot be inspected,
        // for example because it is elevated or belongs to another installation.
        internal static State Inspect(string exe, out int pid, out string arguments) {
            pid = 0; arguments = "";
            string name = Path.GetFileNameWithoutExtension(exe);
            if (!IsRunning(name)) return State.None;
            var state = State.None;
            using (var search = new ManagementObjectSearcher(
                "SELECT ProcessId, ParentProcessId, ExecutablePath, CommandLine FROM Win32_Process WHERE Name = '" + name + ".exe'"))
            using (var found = search.Get()) {
                foreach (ManagementObject item in found) {
                    using (item) {
                        string line = item["CommandLine"] as string;
                        if (line != null && line.Contains("--type=")) continue;
                        if (line == null || !string.Equals(item["ExecutablePath"] as string, exe, StringComparison.OrdinalIgnoreCase)) {
                            if (state == State.None) state = State.Unknown;
                            continue;
                        }
                        if (IsHelper(Convert.ToInt32(item["ParentProcessId"]))) return State.Patched;
                        state = State.Standard;
                        pid = Convert.ToInt32(item["ProcessId"]);
                        arguments = KeptArguments(line);
                    }
                }
            }
            return state;
        }

        // Only Blitz's own restart markers survive; pipe handles of the old session must not.
        internal static string KeptArguments(string line) {
            var kept = new List<string>();
            foreach (Match match in Regex.Matches(line, @"(?<=\s)--(?:updated|relaunch|crash_relaunch|autostart)(?=\s|$)"))
                if (!kept.Contains(match.Value)) kept.Add(match.Value);
            return string.Join(" ", kept);
        }

        internal static bool Stop(int pid) {
            try {
                using (var process = Process.GetProcessById(pid)) {
                    process.Kill();
                    return process.WaitForExit(10000);
                }
            } catch (ArgumentException) { return true; }
            catch (InvalidOperationException) { return true; }
            catch (System.ComponentModel.Win32Exception) { return false; }
        }

        // The watcher runs from the temp folder so that the Blitz installer never
        // finds a running or locked file inside the installation it is replacing.
        internal static void StartWatcher(string exe, bool attached) {
            string helper = Assembly.GetExecutingAssembly().Location;
            Directory.CreateDirectory(watchers);
            foreach (string old in Directory.GetFiles(watchers, "watch-*.exe")) {
                try { File.Delete(old); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            string copy = Path.Combine(watchers, "watch-" + Guid.NewGuid().ToString("N") + ".exe");
            File.Copy(helper, copy);
            using (Process.Start(new ProcessStartInfo(copy, "watch \"" + exe + "\" \"" + helper + "\" " + (attached ? "attached" : "early")) {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = watchers
            })) { }
        }

        internal static void Watch(string exe, string helper, bool attached) {
            var total = Stopwatch.StartNew();
            var quiet = Stopwatch.StartNew();
            bool updating = false;
            while (quiet.Elapsed < grace && total.Elapsed < limit) {
                int pid;
                string arguments;
                switch (Inspect(exe, out pid, out arguments)) {
                    case State.Patched:
                    case State.Unknown: return;
                    case State.Standard:
                        if (!File.Exists(helper)) return;
                        using (Process.Start(new ProcessStartInfo(helper, "launch --dir \"" + Path.GetDirectoryName(exe) + "\"") {
                            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe)
                        })) { }
                        return;
                }
                if (IsUpdating()) { updating = true; quiet.Restart(); }
                Thread.Sleep(200);
            }
            if (!attached && !updating) throw new IOException("Blitz closed before the desktop filter could attach.");
        }

        static bool IsRunning(string name) {
            var found = Process.GetProcessesByName(name);
            foreach (var process in found) process.Dispose();
            return found.Length > 0;
        }

        static bool IsHelper(int pid) {
            try { using (var parent = Process.GetProcessById(pid)) return parent.ProcessName == "BlitzAdblock"; }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        // Update packages are named Blitz-<version>.exe or Blitz-<old>-to-Blitz-<new>.exe.
        static bool IsUpdating() {
            bool found = false;
            foreach (var process in Process.GetProcesses()) {
                using (process) {
                    try { found |= Regex.IsMatch(process.ProcessName, @"^Blitz-\d", RegexOptions.IgnoreCase); }
                    catch (InvalidOperationException) { }
                }
            }
            return found;
        }
    }
}
