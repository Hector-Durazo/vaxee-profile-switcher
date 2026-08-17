using VaxeeProfileSwitcher;

const ushort VaxeeVendorId = 0x3057;
const ushort VaxeeProductId = 0x2002;

return args switch
{
    ["list"] => ListDevices(),
    ["set", var rate] => SetRate(rate, dryRun: false),
    ["set", var rate, "--dry-run"] => SetRate(rate, dryRun: true),
    ["mode", var mode] => SetMode(mode, dryRun: false),
    ["mode", var mode, "--dry-run"] => SetMode(mode, dryRun: true),
    ["apps", "list"] => ListTriggerApps(),
    ["apps", "add", var process] => AddTriggerApp(process),
    ["apps", "remove", var process] => RemoveTriggerApp(process),
    ["config", "path"] => ShowConfigPath(),
    ["watch"] => Watch(dryRun: false),
    ["watch", "--dry-run"] => Watch(dryRun: true),
    _ => ShowHelp()
};

int ListDevices()
{
    var devices = HidDevice.Enumerate(VaxeeVendorId, VaxeeProductId).ToList();

    if (devices.Count == 0)
    {
        Console.Error.WriteLine("No connected VAXEE 8K Wireless device was found (VID 3057, PID 2002).");
        return 1;
    }

    foreach (var device in devices)
    {
        Console.WriteLine(device.DevicePath);
        Console.WriteLine($"  Usage page: 0x{device.UsagePage:X4}; usage: 0x{device.Usage:X4}");
        Console.WriteLine($"  Reports: input={device.InputReportLength}, output={device.OutputReportLength}, feature={device.FeatureReportLength}");
        Console.WriteLine($"  Vendor-defined configuration candidate: {device.IsConfigurationCandidate}");
        if (device.IsConfigurationCandidate)
        {
            var probe = device.ProbeFeatureReport(PollingRateProtocol.ReportId);
            Console.WriteLine($"  Feature report 0x{PollingRateProtocol.ReportId:X2}: {(probe.Success ? "readable" : $"not readable (Windows error {probe.WindowsError})")}");
            if (probe.Success)
            {
                Console.WriteLine($"  Feature data: {Convert.ToHexString(probe.Data.AsSpan(0, Math.Min(16, probe.Data.Length)))}");
            }
        }
    }

    return 0;
}

int SetRate(string rateText, bool dryRun)
{
    if (!PollingRateProtocol.TryGetRateCode(rateText, out var rate, out var rateCode))
    {
        Console.Error.WriteLine("Supported polling rates are 1000 and 8000 Hz.");
        return 2;
    }

    return SendTransaction($"polling rate to {rate} Hz", PollingRateProtocol.CreateTransaction(rateCode), dryRun);
}

int SetMode(string modeText, bool dryRun)
{
    if (!CompetitiveModeProtocol.TryParse(modeText, out var competitiveEnabled))
    {
        Console.Error.WriteLine("Supported modes are standard and competitive.");
        return 2;
    }

    var modeName = competitiveEnabled ? "Competitive Mode" : "Standard Mode";
    return SendTransaction($"mode to {modeName}", CompetitiveModeProtocol.CreateTransaction(competitiveEnabled), dryRun);
}

int SendTransaction(string description, IReadOnlyList<byte[]> reports, bool dryRun)
{
    if (dryRun)
    {
        Console.WriteLine($"Dry run: would set the VAXEE {description}.");
        PollingRateProtocol.PrintTransaction(reports);
        return 0;
    }

    var candidates = HidDevice.Enumerate(VaxeeVendorId, VaxeeProductId)
        .Where(device => device.IsConfigurationCandidate)
        .Where(device => device.ProbeFeatureReport(PollingRateProtocol.ReportId).Success)
        .ToList();

    if (candidates.Count == 0)
    {
        Console.Error.WriteLine("The VAXEE dongle is connected, but its writable vendor-defined HID collection was not found.");
        Console.Error.WriteLine("Close the VAXEE web configurator and run `VaxeeProfileSwitcher list` for diagnostics.");
        return 1;
    }

    if (candidates.Count > 1)
    {
        Console.Error.WriteLine("More than one VAXEE configuration collection matched. Refusing to guess.");
        foreach (var candidate in candidates)
        {
            Console.Error.WriteLine(candidate.DevicePath);
        }

        return 1;
    }

    try
    {
        candidates[0].SendFeatureTransaction(reports, TimeSpan.FromMilliseconds(450));
        Console.WriteLine($"VAXEE transaction sent: {description}.");
        return 0;
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine($"Failed to configure the VAXEE dongle: {exception.Message}");
        return 1;
    }
}

int Watch(bool dryRun)
{
    using var watcherMutex = new Mutex(
        initiallyOwned: true,
        name: @"Local\VaxeeProfileSwitcher.Watcher",
        createdNew: out var ownsWatcherMutex);

    if (!ownsWatcherMutex)
    {
        WatcherLog.Write("Another watcher instance is already running; exiting.");
        return 0;
    }

    using var stop = new ManualResetEventSlim();
    Console.CancelKeyPress += (_, eventArgs) =>
    {
        eventArgs.Cancel = true;
        stop.Set();
    };

    WatcherLog.Write(dryRun
        ? "Dry-run watcher started. No HID reports will be sent."
        : "Watcher started. Close the VAXEE web configurator while this is running.");
    WatcherLog.Write($"Configuration: {SwitcherConfig.ConfigPath}");
    WatcherLog.Write("Configured trigger running = Competitive Mode; no trigger running = Standard Mode.");

    bool? lastAppliedGameState = null;
    var retryAfter = DateTimeOffset.MinValue;
    var config = new SwitcherConfig();
    try
    {
        config = SwitcherConfig.LoadOrCreate();
    }
    catch (Exception exception)
    {
        WatcherLog.Write($"Unable to load configuration; using the built-in CS2 default: {exception.Message}", isError: true);
    }

    while (!stop.IsSet)
    {
        try
        {
            config = SwitcherConfig.LoadOrCreate();
        }
        catch (Exception exception)
        {
            WatcherLog.Write($"Unable to reload configuration; retaining the last valid version: {exception.Message}", isError: true);
        }

        var runningTrigger = config.TriggerProcesses.FirstOrDefault(IsProcessRunning);
        var gameRunning = runningTrigger is not null;

        if (gameRunning != lastAppliedGameState && DateTimeOffset.UtcNow >= retryAfter)
        {
            var targetMode = gameRunning ? "competitive" : "standard";
            var reason = gameRunning
                ? $"{runningTrigger}.exe detected"
                : "no configured trigger process is running";
            WatcherLog.Write($"{reason}; selecting {targetMode} mode.");

            var result = SetMode(targetMode, dryRun);
            if (result == 0)
            {
                lastAppliedGameState = gameRunning;
                retryAfter = DateTimeOffset.MinValue;
            }
            else
            {
                retryAfter = DateTimeOffset.UtcNow.AddSeconds(5);
                WatcherLog.Write("Mode change failed; will retry in five seconds.", isError: true);
            }
        }

        stop.Wait(TimeSpan.FromMilliseconds(config.PollIntervalMilliseconds));
    }

    WatcherLog.Write("Watcher stopped.");
    watcherMutex.ReleaseMutex();
    return 0;
}

int ListTriggerApps()
{
    var config = SwitcherConfig.LoadOrCreate();
    Console.WriteLine($"Configuration: {SwitcherConfig.ConfigPath}");
    Console.WriteLine("Competitive Mode trigger processes:");
    foreach (var process in config.TriggerProcesses)
    {
        Console.WriteLine($"  {process}.exe");
    }

    return 0;
}

int AddTriggerApp(string processText)
{
    var processName = SwitcherConfig.NormalizeProcessName(processText);
    if (processName.Length == 0)
    {
        Console.Error.WriteLine("Provide an executable name such as valorant-win64-shipping.exe.");
        return 2;
    }

    var config = SwitcherConfig.LoadOrCreate();
    if (config.TriggerProcesses.Contains(processName, StringComparer.OrdinalIgnoreCase))
    {
        Console.WriteLine($"{processName}.exe is already configured.");
        return 0;
    }

    config.TriggerProcesses.Add(processName);
    config.NormalizeAndValidate();
    config.Save();
    Console.WriteLine($"Added {processName}.exe. The running watcher will pick it up automatically.");
    return 0;
}

int RemoveTriggerApp(string processText)
{
    var processName = SwitcherConfig.NormalizeProcessName(processText);
    var config = SwitcherConfig.LoadOrCreate();
    var removed = config.TriggerProcesses.RemoveAll(
        configured => string.Equals(configured, processName, StringComparison.OrdinalIgnoreCase));

    if (removed == 0)
    {
        Console.WriteLine($"{processName}.exe was not configured.");
        return 0;
    }

    config.NormalizeAndValidate();
    config.Save();
    Console.WriteLine($"Removed {processName}.exe. The running watcher will pick it up automatically.");
    return 0;
}

int ShowConfigPath()
{
    SwitcherConfig.LoadOrCreate();
    Console.WriteLine(SwitcherConfig.ConfigPath);
    return 0;
}

bool IsProcessRunning(string processName)
{
    try
    {
        var processes = System.Diagnostics.Process.GetProcessesByName(processName);
        foreach (var process in processes)
        {
            process.Dispose();
        }

        return processes.Length > 0;
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine($"Unable to inspect running processes: {exception.Message}");
        return false;
    }
}

int ShowHelp()
{
    Console.WriteLine("VAXEE NP-01 Ergo Wireless profile switcher");
    Console.WriteLine();
    Console.WriteLine("Usage:");
    Console.WriteLine("  VaxeeProfileSwitcher list");
    Console.WriteLine("  VaxeeProfileSwitcher set 1000 --dry-run");
    Console.WriteLine("  VaxeeProfileSwitcher set 8000 --dry-run");
    Console.WriteLine("  VaxeeProfileSwitcher set 1000");
    Console.WriteLine("  VaxeeProfileSwitcher set 8000");
    Console.WriteLine("  VaxeeProfileSwitcher mode standard");
    Console.WriteLine("  VaxeeProfileSwitcher mode competitive");
    Console.WriteLine("  VaxeeProfileSwitcher apps list");
    Console.WriteLine("  VaxeeProfileSwitcher apps add <process.exe>");
    Console.WriteLine("  VaxeeProfileSwitcher apps remove <process.exe>");
    Console.WriteLine("  VaxeeProfileSwitcher config path");
    Console.WriteLine("  VaxeeProfileSwitcher watch --dry-run");
    Console.WriteLine("  VaxeeProfileSwitcher watch");
    return 2;
}
