using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

// Mimics Blitz: a patched start with a pending update hands over to an unpatched "--updated" start.
internal static class FakeBlitz {
    static void Main() {
        string line = Environment.CommandLine;
        bool patched = line.Contains("--remote-debugging-pipe");
        string pending = Environment.GetEnvironmentVariable("BLITZ_TEST_LOG") + ".pending";
        File.AppendAllText(Environment.GetEnvironmentVariable("BLITZ_TEST_LOG"),
            (patched ? "patched" : "standard") + (line.Contains("--updated") ? " updated" : "") + "\n");
        if (patched && File.Exists(pending)) {
            File.Delete(pending);
            // Shell execution keeps the debugging pipes out of the restarted process.
            Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--updated") { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden });
            return;
        }
        Thread.Sleep(60000);
    }
}
