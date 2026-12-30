using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using TL;
using WTelegram;

RunLogger? logger = null;

try
{
    LoadEnvironmentFiles();
    MigrateLegacyApplicationData();
    ConsoleVerbosity verbosity = GetConsoleVerbosity();
    string sessionPath = PrepareSessionPath();
    logger = new RunLogger(GetLogPath(), verbosity);
    Helpers.Log = logger.Telegram;

    string? Config(string what) => what switch
    {
        "api_id" => Environment.GetEnvironmentVariable("TELEGRAM_API_ID") ?? throw new InvalidOperationException("TELEGRAM_API_ID is not set. Configure it in process environment, .env, or .env.local."),
        "api_hash" => Environment.GetEnvironmentVariable("TELEGRAM_API_HASH") ?? throw new InvalidOperationException("TELEGRAM_API_HASH is not set. Configure it in process environment, .env, or .env.local."),
        "phone_number" => Environment.GetEnvironmentVariable("TELEGRAM_PHONE") ?? throw new InvalidOperationException("TELEGRAM_PHONE is not set. Configure it in process environment, .env, or .env.local."),
        "verification_code" => ReadConsoleValue("Enter verification code:"),
        "device_model" => GetConfiguredDeviceModel(),
        "app_version" => "1.0.0",
        "system_version" => $"{RuntimeInformation.OSDescription}; .NET {Environment.Version}",
        "session_pathname" => sessionPath,
        _ => null
    };

    await using var client = new Client(Config);
    logger.Information("Signing in to Telegram.");
    await client.LoginUserIfNeeded();
    SecureSessionFile(sessionPath);

    string outputDirectory = Path.Combine(GetApplicationDataDirectory(), "Reports");
    Directory.CreateDirectory(outputDirectory);
    SecureSessionDirectory(outputDirectory);
    logger.Debug("Loading channels from the main (non-archived) folder.");
    var mainDialogs = await client.Messages_GetAllDialogs(folder_id: 0);
    var mainChannels = GetChannelsInFolder(mainDialogs);
    await WriteChannelListsAsync(mainChannels, "non_archived_channels", outputDirectory, logger);
    var activityEntries = mainChannels
        .Select(entry => (Folder: "Main", Entry: entry))
        .ToList();

    logger.Debug("Loading channels from the Archive folder.");
    var archivedDialogs = await client.Messages_GetAllDialogs(folder_id: 1);
    var archivedChannels = GetChannelsInFolder(archivedDialogs);
    await WriteChannelListsAsync(archivedChannels, "archived_channels", outputDirectory, logger);
    activityEntries.AddRange(archivedChannels.Select(entry => (Folder: "Archive", Entry: entry)));

    string activityReportPath = Path.Combine(outputDirectory, "channels_activity_report.csv");
    await WriteActivityReportAsync(activityEntries, activityReportPath, DateTime.UtcNow);
    SecureSessionFile(activityReportPath);
    logger.Information($"Channel activity report saved to: {activityReportPath}");

    logger.Information("Analysis completed. No channels were left.");
}
catch (RpcException ex)
{
    ReportError(logger, $"Telegram API or authentication error: {ex.Message}");
    Environment.ExitCode = 1;
}
catch (SocketException ex)
{
    ReportError(logger, $"Could not connect to Telegram: {ex.Message}");
    Environment.ExitCode = 1;
}
catch (HttpRequestException ex)
{
    ReportError(logger, $"Network request to Telegram failed: {ex.Message}");
    Environment.ExitCode = 1;
}
catch (IOException ex)
{
    ReportError(logger, $"Could not read configuration or write the output file: {ex.Message}");
    Environment.ExitCode = 1;
}
catch (UnauthorizedAccessException ex)
{
    ReportError(logger, $"Permission denied while reading configuration or writing the output file: {ex.Message}");
    Environment.ExitCode = 1;
}
catch (InvalidOperationException ex)
{
    ReportError(logger, $"Configuration error: {ex.Message}");
    Environment.ExitCode = 1;
}
catch (SecurityException ex)
{
    ReportError(logger, $"Could not secure the Telegram session file: {ex.Message}");
    Environment.ExitCode = 1;
}
catch (Exception ex)
{
    ReportError(logger, $"Unexpected failure: {ex}");
    Environment.ExitCode = 1;
}
finally
{
    logger?.Dispose();
}

static void ReportError(RunLogger? logger, string message)
{
    if (logger is null)
        Console.Error.WriteLine(message);
    else
        logger.Error(message);
}

static (Channel Channel, Dialog Dialog, DateTime? LastPostDate)[] GetChannelsInFolder(Messages_Dialogs dialogs)
{
    var channelsById = dialogs.chats.Values
        .OfType<Channel>()
        .ToDictionary(channel => channel.id);
    var messagesByChannelAndId = dialogs.messages
        .OfType<Message>()
        .Where(message => message.peer_id is PeerChannel)
        .GroupBy(message => (((PeerChannel)message.peer_id).channel_id, message.id))
        .ToDictionary(group => group.Key, group => group.First());

    return dialogs.dialogs
        .OfType<Dialog>()
        .Where(dialog => dialog.peer is PeerChannel)
        .Select(dialog =>
        {
            var peer = (PeerChannel)dialog.peer;
            if (!channelsById.TryGetValue(peer.channel_id, out var channel))
                return ((Channel Channel, Dialog Dialog, DateTime? LastPostDate)?)null;

            DateTime? lastPostDate = messagesByChannelAndId.TryGetValue((peer.channel_id, dialog.top_message), out var message)
                ? message.date
                : null;
            return (channel, dialog, lastPostDate);
        })
        .Where(entry => entry is not null)
        .Select(entry => entry!.Value)
        .ToArray();
}

static async Task WriteChannelListsAsync(
    (Channel Channel, Dialog Dialog, DateTime? LastPostDate)[] entries,
    string filePrefix,
    string outputDirectory,
    RunLogger logger)
{
    var channelsWithLinks = entries
        .Where(entry => !string.IsNullOrWhiteSpace(entry.Channel.username))
        .ToArray();
    var channelsWithoutLinks = entries
        .Where(entry => string.IsNullOrWhiteSpace(entry.Channel.username))
        .ToArray();

    string linkedChannelsPath = Path.Combine(outputDirectory, $"{filePrefix}_links.txt");
    string linklessChannelsPath = Path.Combine(outputDirectory, $"{filePrefix}_without_links.txt");
    string[] linkedChannelLines = channelsWithLinks
        .Select(entry => $"{entry.Channel.title}: https://t.me/{entry.Channel.username}")
        .ToArray();
    string[] linklessChannelLines = channelsWithoutLinks
        .Select(entry => $"{entry.Channel.title}: ID {entry.Channel.id}")
        .ToArray();

    await File.WriteAllLinesAsync(linkedChannelsPath, linkedChannelLines);
    await File.WriteAllLinesAsync(linklessChannelsPath, linklessChannelLines);
    SecureSessionFile(linkedChannelsPath);
    SecureSessionFile(linklessChannelsPath);

    logger.Debug($"Channels with public links saved to: {linkedChannelsPath}");
    logger.Debug($"Channels without public links saved to: {linklessChannelsPath}");
    logger.Summary($"{filePrefix}: {entries.Length} channels; {channelsWithLinks.Length} with links; {channelsWithoutLinks.Length} without links.");
}

static async Task WriteActivityReportAsync(
    IEnumerable<(string Folder, (Channel Channel, Dialog Dialog, DateTime? LastPostDate) Entry)> entries,
    string outputPath,
    DateTime nowUtc)
{
    string[] lines = ["folder,activity_group,title,channel_id,public_link,membership_date_utc,last_post_date_utc,unread_message_count"];
    lines = lines.Concat(entries
        .Select(item => new
        {
            item.Folder,
            item.Entry.Channel.title,
            item.Entry.Channel.id,
            item.Entry.Channel.username,
            JoinedAt = item.Entry.Channel.date,
            item.Entry.LastPostDate,
            UnreadCount = item.Entry.Dialog.unread_count,
            ActivityGroup = GetActivityGroup(item.Entry.LastPostDate, nowUtc),
            ActivityGroupRank = GetActivityGroupRank(item.Entry.LastPostDate, nowUtc)
        })
        .OrderBy(item => item.ActivityGroupRank)
        .ThenBy(item => item.Folder, StringComparer.Ordinal)
        .ThenBy(item => item.title, StringComparer.OrdinalIgnoreCase)
        .Select(item => string.Join(',', new[]
        {
            Csv(item.Folder),
            Csv(item.ActivityGroup),
            Csv(item.title),
            item.id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Csv(string.IsNullOrWhiteSpace(item.username) ? "" : $"https://t.me/{item.username}"),
            Csv(item.JoinedAt == DateTime.MinValue ? "" : item.JoinedAt.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture)),
            Csv(item.LastPostDate?.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture) ?? ""),
            item.UnreadCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
        })))
        .ToArray();

    await File.WriteAllLinesAsync(outputPath, lines);
    SecureSessionFile(outputPath);
}

static string GetActivityGroup(DateTime? lastPostDate, DateTime nowUtc)
{
    if (lastPostDate is null)
        return "Unknown activity";

    TimeSpan age = nowUtc - lastPostDate.Value.ToUniversalTime();
    if (age >= TimeSpan.FromDays(365))
        return "No post in 1+ year";
    if (age >= TimeSpan.FromDays(180))
        return "No post in 6-12 months";
    return "Posted in last 6 months";
}

static int GetActivityGroupRank(DateTime? lastPostDate, DateTime nowUtc)
{
    if (lastPostDate is null)
        return 3;

    TimeSpan age = nowUtc - lastPostDate.Value.ToUniversalTime();
    if (age >= TimeSpan.FromDays(365))
        return 0;
    if (age >= TimeSpan.FromDays(180))
        return 1;
    return 2;
}

static string Csv(string value) => $"\"{value.Replace("\"", "\"\"")}\"";

static string ReadConsoleValue(string prompt)
{
    Console.Out.Flush();
    Console.Error.WriteLine(prompt);
    Console.Error.Flush();
    return Console.ReadLine() ?? throw new InvalidOperationException("No verification code was provided on the console input.");
}

static ConsoleVerbosity GetConsoleVerbosity() => Environment.GetEnvironmentVariable("TELEGRAMCHANNELMANAGER_LOG_LEVEL")?.Trim().ToLowerInvariant() switch
{
    null or "" or "normal" or "info" or "information" or "warning" or "error" => ConsoleVerbosity.Normal,
    "quiet" => ConsoleVerbosity.Quiet,
    "debug" or "trace" => ConsoleVerbosity.Debug,
    var value => throw new InvalidOperationException($"Unsupported TELEGRAMCHANNELMANAGER_LOG_LEVEL '{value}'. Use quiet, normal, or debug.")
};

static string GetLogPath() => Path.Combine(GetApplicationDataDirectory(), "TelegramChannelManager.log");

static string GetDeviceModel() => $"TelegramChannelManager {RuntimeInformation.OSArchitecture} ({GetInstallationId()})";

static string GetConfiguredDeviceModel()
{
    const int maxDeviceModelLength = 64;
    string? configuredName = Environment.GetEnvironmentVariable("TELEGRAM_DEVICE_NAME")?.Trim();
    string deviceModel = string.IsNullOrWhiteSpace(configuredName) ? GetDeviceModel() : configuredName;
    if (deviceModel.Length > maxDeviceModelLength)
        throw new InvalidOperationException($"TELEGRAM_DEVICE_NAME must be {maxDeviceModelLength} characters or fewer.");

    return deviceModel;
}

static string PrepareSessionPath()
{
    string applicationDataDirectory = GetApplicationDataDirectory();
    Directory.CreateDirectory(applicationDataDirectory);
    SecureSessionDirectory(applicationDataDirectory);

    string sessionPath = Path.Combine(applicationDataDirectory, "WTelegram.session");
    string legacySessionPath = Path.Combine(AppContext.BaseDirectory, "WTelegram.session");
    if (!File.Exists(sessionPath) && File.Exists(legacySessionPath))
        File.Move(legacySessionPath, sessionPath);

    if (File.Exists(sessionPath))
        SecureSessionFile(sessionPath);

    return sessionPath;
}

static string GetApplicationDataDirectory()
{
    string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    if (string.IsNullOrWhiteSpace(localAppData))
        throw new InvalidOperationException("The operating system did not provide a local application-data directory.");

    return Path.Combine(localAppData, "TelegramChannelManager");
}

static void MigrateLegacyApplicationData()
{
    string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    if (string.IsNullOrWhiteSpace(localAppData))
        throw new InvalidOperationException("The operating system did not provide a local application-data directory.");

    string oldDirectory = Path.Combine(localAppData, "MyTelegramCleaner");
    string newDirectory = Path.Combine(localAppData, "TelegramChannelManager");
    if (!Directory.Exists(oldDirectory))
        return;

    Directory.CreateDirectory(newDirectory);
    SecureSessionDirectory(newDirectory);

    foreach (string oldFile in Directory.EnumerateFiles(oldDirectory))
    {
        string oldFileName = Path.GetFileName(oldFile);
        string newFileName = oldFileName switch
        {
            "MyTelegramCleaner.log" => "TelegramChannelManager.log",
            _ when oldFileName.StartsWith("MyTelegramCleaner.log.old.", StringComparison.Ordinal) => "TelegramChannelManager.log" + oldFileName["MyTelegramCleaner.log".Length..],
            _ => oldFileName
        };
        string newFile = Path.Combine(newDirectory, newFileName);
        if (!File.Exists(newFile))
            File.Move(oldFile, newFile);
    }

    string oldReportsDirectory = Path.Combine(oldDirectory, "Reports");
    string newReportsDirectory = Path.Combine(newDirectory, "Reports");
    if (Directory.Exists(oldReportsDirectory))
    {
        Directory.CreateDirectory(newReportsDirectory);
        SecureSessionDirectory(newReportsDirectory);
        foreach (string oldReport in Directory.EnumerateFiles(oldReportsDirectory))
        {
            string newReport = Path.Combine(newReportsDirectory, Path.GetFileName(oldReport));
            if (!File.Exists(newReport))
                File.Move(oldReport, newReport);
            SecureSessionFile(newReport);
        }
    }
}

static void SecureSessionDirectory(string path)
{
    if (!OperatingSystem.IsWindows())
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
}

static void SecureSessionFile(string path)
{
    if (!OperatingSystem.IsWindows() && File.Exists(path))
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
}

static string GetInstallationId()
{
    string directory = GetApplicationDataDirectory();
    Directory.CreateDirectory(directory);
    SecureSessionDirectory(directory);

    string idPath = Path.Combine(directory, "installation-id");
    if (File.Exists(idPath))
    {
        string savedId = File.ReadAllText(idPath).Trim();
        if (IsValidInstallationId(savedId))
            return savedId;

        string replacementId = Convert.ToHexString(RandomNumberGenerator.GetBytes(4));
        File.WriteAllText(idPath, replacementId);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(idPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return replacementId;
    }

    string installationId = Convert.ToHexString(RandomNumberGenerator.GetBytes(4));
    try
    {
        using var installationIdFile = new FileStream(idPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(installationIdFile);
        writer.Write(installationId);
    }
    catch (IOException) when (File.Exists(idPath))
    {
        string concurrentId = File.ReadAllText(idPath).Trim();
        if (IsValidInstallationId(concurrentId))
            return concurrentId;

        throw new IOException("A concurrent process created an invalid installation ID file.");
    }

    if (!OperatingSystem.IsWindows())
        File.SetUnixFileMode(idPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);

    return installationId;
}

static bool IsValidInstallationId(string value) =>
    value.Length == 8 && value.All(Uri.IsHexDigit);

static void LoadEnvironmentFiles()
{
    HashSet<string> fileLoadedKeys = [];

    foreach (string directory in GetSearchDirectories())
    {
        LoadEnvironmentFile(Path.Combine(directory, ".env"), fileLoadedKeys);
        LoadEnvironmentFile(Path.Combine(directory, ".env.local"), fileLoadedKeys);
    }
}

static IEnumerable<string> GetSearchDirectories()
{
    HashSet<string> uniqueDirectories = new(StringComparer.OrdinalIgnoreCase);

    foreach (string root in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
    {
        if (string.IsNullOrWhiteSpace(root))
            continue;

        Stack<string> directories = new();

        for (DirectoryInfo? current = new(root); current is not null; current = current.Parent)
            directories.Push(current.FullName);

        while (directories.Count > 0)
        {
            string directory = directories.Pop();
            if (uniqueDirectories.Add(directory))
                yield return directory;
        }
    }
}

static void LoadEnvironmentFile(string path, HashSet<string> fileLoadedKeys)
{
    if (!File.Exists(path))
        return;

    foreach (string rawLine in File.ReadLines(path))
    {
        string line = rawLine.Trim();
        if (line.Length == 0 || line.StartsWith('#'))
            continue;

        int separatorIndex = line.IndexOf('=');
        if (separatorIndex <= 0)
            continue;

        string key = line[..separatorIndex].Trim();
        string value = line[(separatorIndex + 1)..].Trim();

        if (value.Length >= 2 && ((value.StartsWith('"') && value.EndsWith('"')) || (value.StartsWith('\'') && value.EndsWith('\''))))
            value = value[1..^1];

        string? existingValue = Environment.GetEnvironmentVariable(key);
        bool cameFromFile = fileLoadedKeys.Contains(key);

        if (existingValue is not null && !cameFromFile)
            continue;

        Environment.SetEnvironmentVariable(key, value);
        fileLoadedKeys.Add(key);
    }
}
