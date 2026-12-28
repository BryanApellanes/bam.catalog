using Bam.Catalog.Onboarding.Tests;
using Bam.Console;

namespace Bam.Application
{
    [Serializable]
    class Program
    {
        static void Main(string[] args)
        {
            // The host race test starts this program twice as separate writer processes.
            if (args.Length > 0 && args[0] == HostRaceWriter.Switch)
            {
                Environment.Exit(HostRaceWriter.Run(args));
            }
            BamConsoleContext.StaticMain(args);
        }
    }
}
