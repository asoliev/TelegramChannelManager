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

    Console.WriteLine(File.Exists(sessionPath)
        ? $"Saved Telegram session found: {sessionPath} (last modified {File.GetLastWriteTime(sessionPath).ToLocalTime():g}). Telegram will validate it when connecting."
        : $"No saved Telegram session found at {sessionPath}. Sign-in is required; have your phone and verification details ready.");

    string? Config(string what) => what switch
    {
        "api_id" => Environment.GetEnvironmentVariable("TELEGRAM_API_ID") ?? throw new InvalidOperationException("TELEGRAM_API_ID is not set. Configure it in process environment, .env, or .env.local."),
        "api_hash" => Environment.GetEnvironmentVariable("TELEGRAM_API_HASH") ?? throw new InvalidOperationException("TELEGRAM_API_HASH is not set. Configure it in process environment, .env, or .env.local."),
        "user_id" => "-1",
        "phone_number" => GetPhoneNumber(),
        "verification_code" => ReadConsoleValue("Enter verification code:"),
        "first_name" => ReadConsoleValue("Enter first name to complete Telegram account registration:"),
        "last_name" => ReadConsoleValue("Enter last name to complete Telegram account registration:"),
        "password" => ReadConsoleValue("Enter Telegram two-step verification password:"),
        "device_model" => GetConfiguredDeviceModel(),
        "app_version" => "1.0.0",
        "system_version" => $"{RuntimeInformation.OSDescription}; .NET {Environment.Version}",
        "session_pathname" => sessionPath,
        _ => null
    };

    await using var client = new Client(Config);
    logger.Information("Signing in to Telegram.");
    User currentUser = await client.LoginUserIfNeeded();
    SecureSessionFile(sessionPath);

    Console.WriteLine($"Signed in to Telegram as {GetDisplayName(currentUser)} (user ID {currentUser.id}).");
    await PrintCurrentSessionInfoAsync(client);
    await RunMenuAsync(client, logger);
}
catch (RpcException ex)
{
    string message = IsSessionAuthenticationError(ex.Message)
        ? $"Telegram rejected the saved authorization: {ex.Message} Sign in again; if it keeps failing, revoke this app session in Telegram Devices and retry."
        : $"Telegram API or authentication error: {ex.Message}";
    ReportError(logger, message);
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

static async Task RunMenuAsync(Client client, RunLogger logger)
{
    while (true)
    {
        Console.WriteLine();
        Console.WriteLine("Choose an action:");
        Console.WriteLine("1. Analyze a specific channel (post count and duplicate text posts)");
        Console.WriteLine("2. Export channel lists and activity report");
        Console.WriteLine("0. Exit");
        Console.Write("Selection: ");

        string? selection = Console.ReadLine()?.Trim();
        switch (selection)
        {
            case "1":
                await AnalyzeChannelAsync(client, logger);
                break;
            case "2":
                await ExportChannelListsAsync(client, logger);
                break;
            case "0":
            case null:
                Console.WriteLine("Goodbye.");
                return;
            default:
                Console.WriteLine("Choose 1, 2, or 0.");
                break;
        }
    }
}

static async Task AnalyzeChannelAsync(Client client, RunLogger logger)
{
    var channels = await LoadChannelsAsync(client, logger);
    if (channels.Length == 0)
    {
        Console.WriteLine("No channels were found in the main or Archive folders.");
        return;
    }

    Console.Write("Enter a channel @username, public t.me link, exact title, or numeric channel ID: ");
    string identifier = Console.ReadLine()?.Trim() ?? "";
    var matches = FindChannels(channels, identifier);
    if (matches.Length == 0)
    {
        Console.WriteLine("No matching channel was found in your main or Archive folders.");
        return;
    }
    if (matches.Length > 1)
    {
        Console.WriteLine("That title matches more than one channel. Retry using its @username or numeric channel ID.");
        return;
    }

    var selected = matches[0];
    var peer = new InputPeerChannel(selected.Channel.id, selected.Channel.access_hash);
    Console.WriteLine("Scanning accessible channel history to count posts and detect duplicate text/captions.");
    var analysis = await AnalyzeChannelHistoryAsync(client, peer);
    Console.WriteLine($"Channel: {selected.Channel.title}");
    Console.WriteLine($"Posts found in accessible history: {analysis.PostCount}");
    if (analysis.DuplicateGroups.Count == 0)
    {
        Console.WriteLine("No repeated text posts were found in the accessible history.");
        return;
    }

    Console.WriteLine($"Found {analysis.DuplicateGroups.Count} repeated text group(s):");
    foreach (var group in analysis.DuplicateGroups)
        Console.WriteLine($"  Post IDs: {string.Join(", ", group.MessageIds)}");
}

static async Task<(int PostCount, List<(string Hash, List<int> MessageIds)> DuplicateGroups)> AnalyzeChannelHistoryAsync(
    Client client,
    InputPeerChannel peer)
{
    const int pageSize = 100;
    int offsetId = 0;
    var postsByHash = new Dictionary<string, List<int>>(StringComparer.Ordinal);
    var processedMessageIds = new HashSet<int>();

    while (true)
    {
        var history = await client.Messages_GetHistory(peer, offsetId, default, 0, pageSize, 0, 0, 0);
        MessageBase[] pageMessages = history.Messages;
        if (pageMessages.Length == 0)
            break;

        foreach (Message message in pageMessages.OfType<Message>())
        {
            if (!processedMessageIds.Add(message.id))
                continue;

            string normalizedText = NormalizePostText(message.message);
            if (normalizedText.Length == 0)
                continue;

            string hash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(normalizedText)));
            if (!postsByHash.TryGetValue(hash, out var ids))
                postsByHash.Add(hash, ids = []);
            ids.Add(message.id);
        }

        int oldestId = pageMessages.Min(message => message.ID);
        if (pageMessages.Length < pageSize || oldestId <= 0 || (offsetId > 0 && oldestId >= offsetId))
            break;
        offsetId = oldestId;
    }

    var duplicateGroups = postsByHash
        .Where(item => item.Value.Count > 1)
        .Select(item => (item.Key, item.Value))
        .ToList();
    return (processedMessageIds.Count, duplicateGroups);
}

static async Task PrintCurrentSessionInfoAsync(Client client)
{
    var accountAuthorizations = await client.Account_GetAuthorizations();
    Authorization? currentAuthorization = accountAuthorizations.authorizations
        .FirstOrDefault(authorization => authorization.flags.HasFlag(Authorization.Flags.current));

    Console.WriteLine($"Telegram session TTL setting: {accountAuthorizations.authorization_ttl_days} day(s).");
    if (currentAuthorization is null)
    {
        Console.WriteLine("Telegram did not identify the current device session in its session list.");
        return;
    }

    Console.WriteLine($"Current session created: {currentAuthorization.date_created.ToLocalTime():g}; last active: {currentAuthorization.date_active.ToLocalTime():g}.");
    Console.WriteLine("Session TTL is reported by Telegram; the local session-file timestamp is not used to decide whether it is expired.");
}

static string NormalizePostText(string? text) =>
    string.IsNullOrWhiteSpace(text) ? "" : string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

static (Channel Channel, Dialog Dialog, DateTime? LastPostDate)[] FindChannels(
    (Channel Channel, Dialog Dialog, DateTime? LastPostDate)[] channels,
    string identifier)
{
    string value = identifier.Trim();
    if (TryGetPublicUsernameFromLink(value, out string username))
        value = username;
    if (value.StartsWith('@'))
        value = value[1..];

    return long.TryParse(value, out long id)
        ? channels.Where(entry => entry.Channel.id == id).ToArray()
        : channels.Where(entry =>
            string.Equals(entry.Channel.username, value, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(entry.Channel.title, value, StringComparison.OrdinalIgnoreCase)).ToArray();
}

static bool TryGetPublicUsernameFromLink(string input, out string username)
{
    username = "";
    string candidate = input;
    if (candidate.StartsWith("t.me/", StringComparison.OrdinalIgnoreCase) ||
        candidate.StartsWith("telegram.me/", StringComparison.OrdinalIgnoreCase))
        candidate = $"https://{candidate}";

    if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri) ||
        uri.Scheme is not ("http" or "https") ||
        uri.Host is not ("t.me" or "www.t.me" or "telegram.me" or "www.telegram.me"))
        return false;

    string[] segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
    int usernameIndex = segments.Length > 0 && segments[0].Equals("s", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    if (segments.Length <= usernameIndex)
        return false;

    username = segments[usernameIndex];
    return username.Length > 0 && !username.StartsWith('+') && !username.Equals("joinchat", StringComparison.OrdinalIgnoreCase);
}

static async Task ExportChannelListsAsync(Client client, RunLogger logger)
{
    string outputDirectory = Path.Combine(GetApplicationDataDirectory(), "Reports");
    Directory.CreateDirectory(outputDirectory);
    SecureSessionDirectory(outputDirectory);

    logger.Debug("Loading channels from the main (non-archived) folder.");
    var mainChannels = GetChannelsInFolder(await client.Messages_GetAllDialogs(folder_id: 0));
    await WriteChannelListsAsync(mainChannels, "non_archived_channels", outputDirectory, logger);
    var activityEntries = mainChannels.Select(entry => (Folder: "Main", Entry: entry)).ToList();

    logger.Debug("Loading channels from the Archive folder.");
    var archivedChannels = GetChannelsInFolder(await client.Messages_GetAllDialogs(folder_id: 1));
    await WriteChannelListsAsync(archivedChannels, "archived_channels", outputDirectory, logger);
    activityEntries.AddRange(archivedChannels.Select(entry => (Folder: "Archive", Entry: entry)));

    string activityReportPath = Path.Combine(outputDirectory, "channels_activity_report.csv");
    await WriteActivityReportAsync(activityEntries, activityReportPath, DateTime.UtcNow);
    SecureSessionFile(activityReportPath);
    Console.WriteLine($"Channel lists and activity report saved under: {outputDirectory}");
    logger.Information("Channel list export completed. No channels were left.");
}

static async Task<(Channel Channel, Dialog Dialog, DateTime? LastPostDate)[]> LoadChannelsAsync(Client client, RunLogger logger)
{
    logger.Debug("Loading channels from the main and Archive folders for selection.");
    var main = GetChannelsInFolder(await client.Messages_GetAllDialogs(folder_id: 0));
    var archived = GetChannelsInFolder(await client.Messages_GetAllDialogs(folder_id: 1));
    return main.Concat(archived).GroupBy(entry => entry.Channel.id).Select(group => group.First()).ToArray();
}

static string GetDisplayName(User user)
{
    string name = string.Join(' ', new[] { user.first_name, user.last_name }.Where(part => !string.IsNullOrWhiteSpace(part)));
    if (string.IsNullOrWhiteSpace(name))
        name = "Telegram user";
    if (!string.IsNullOrWhiteSpace(user.username))
        name += $" (@{user.username})";
    return name;
}

static string GetPhoneNumber()
{
    string? phoneNumber = Environment.GetEnvironmentVariable("TELEGRAM_PHONE");
    if (!string.IsNullOrWhiteSpace(phoneNumber))
        return phoneNumber;

    return ReadConsoleValue("Enter your Telegram phone number with country code:");
}

static bool IsSessionAuthenticationError(string message) =>
    message.Contains("AUTH_KEY_UNREGISTERED", StringComparison.OrdinalIgnoreCase) ||
    message.Contains("AUTH_KEY_INVALID", StringComparison.OrdinalIgnoreCase) ||
    message.Contains("SESSION_REVOKED", StringComparison.OrdinalIgnoreCase) ||
    message.Contains("SESSION_EXPIRED", StringComparison.OrdinalIgnoreCase);

static (Channel Channel, Dialog Dialog, DateTime? LastPostDate)[] GetChannelsInFolder(Messages_Dialogs dialogs)
{
    var channelsById = dialogs.chats.Values
        .OfType<Channel>()
        .ToDictionary(channel => channel.id);
    var messagesByChannelAndId = dialogs.messages
        .OfType<MessageBase>()
        .Where(message => message.Peer is PeerChannel)
        .GroupBy(message => (((PeerChannel)message.Peer).channel_id, message.ID))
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
                ? message.Date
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
    string[] legacySessionPaths =
    [
        Path.Combine(Directory.GetCurrentDirectory(), "WTelegram.session"),
        Path.Combine(AppContext.BaseDirectory, "WTelegram.session")
    ];
    if (!File.Exists(sessionPath))
    {
        string? legacySessionPath = legacySessionPaths
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.Ordinal)
            .FirstOrDefault(File.Exists);
        if (legacySessionPath is not null)
            File.Move(legacySessionPath, sessionPath);
    }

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
