using System.Diagnostics;
using System.Reflection;
using Bam.Data.Repositories;

namespace Bam.Catalog.Onboarding.Tests;

/// <summary>
/// One side of the host race (bamtk#518): a separate process that opens the SQLite store, says it's ready, waits for
/// the go file, and writes contoso.dev.whoiam.is straight to the store, past the host store's own check, as a run that
/// raced past it would. It prints "saved" or "refused: why".
/// </summary>
internal static class HostRaceWriter
{
    /// <summary>The program's first argument that starts a writer instead of the test runner.</summary>
    public const string Switch = "--host-race-writer";

    /// <summary>The host both writers race for.</summary>
    public const string Host = "contoso.dev.whoiam.is";

    /// <summary>Runs a writer: <c>--host-race-writer &lt;store directory&gt; &lt;tenant id&gt; &lt;go file&gt;</c>.</summary>
    /// <returns>The exit code: 0 when it wrote or was refused, 2 when it couldn't take part.</returns>
    public static int Run(string[] args)
    {
        try
        {
            DaoRepository repository = OnboardingStores.Sqlite(args[1], "Race");
            System.Console.Out.WriteLine("ready");
            System.Console.Out.Flush();
            DateTime giveUp = DateTime.UtcNow.AddMinutes(5);
            while (!File.Exists(args[3]))
            {
                if (DateTime.UtcNow > giveUp)
                {
                    System.Console.Out.WriteLine("no go");
                    return 2;
                }
                Thread.Sleep(1);
            }
            string result;
            try
            {
                HostData? saved = repository.Create(new HostData { Host = Host, TenantId = args[2], ApplicationHandle = "identity", Level = "dev", Verified = true });
                result = saved is null ? "refused: " + (repository.LastException?.Message ?? "no reason") : "saved";
            }
            catch (Exception ex)
            {
                result = "refused: " + ex.Message;
            }
            System.Console.Out.WriteLine(result.Replace('\n', ' ').Replace('\r', ' '));
            System.Console.Out.Flush();
            return 0;
        }
        catch (Exception ex)
        {
            System.Console.Out.WriteLine("failed: " + ex.GetType().Name + ": " + ex.Message.Replace('\n', ' '));
            return 2;
        }
    }

    /// <summary>Starts a writer as a separate process, in its own working directory.</summary>
    public static Process Start(string storeDirectory, string tenantId, string goFile, string workingDirectory)
    {
        Directory.CreateDirectory(workingDirectory);
        string processPath = Environment.ProcessPath ?? "dotnet";
        bool viaDotnet = string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase);
        ProcessStartInfo start = new ProcessStartInfo(processPath)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        if (viaDotnet)
        {
            start.ArgumentList.Add(Assembly.GetEntryAssembly()!.Location);
        }
        start.ArgumentList.Add(Switch);
        start.ArgumentList.Add(storeDirectory);
        start.ArgumentList.Add(tenantId);
        start.ArgumentList.Add(goFile);
        return Process.Start(start) ?? throw new InvalidOperationException("The writer process didn't start.");
    }
}
