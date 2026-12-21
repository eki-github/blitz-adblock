using System;
using System.IO;
using System.Reflection;

namespace BlitzAdblock {
    // Runs the real launcher and watcher against a stand-in Blitz executable.
    internal static class RestartHarness {
        static int Main(string[] args) {
            string log = Environment.GetEnvironmentVariable("BLITZ_TEST_LOG");
            try {
                if (args[0] == "watch") Takeover.Watch(args[1], args[2], args[3] == "attached");
                else Launcher.Run(Environment.GetEnvironmentVariable("BLITZ_TEST_EXE"), args[0] == "startup", true);
                return 0;
            } catch (Exception e) { File.AppendAllText(log, "ERROR " + e.Message + "\n"); return 1; }
        }
    }
}
