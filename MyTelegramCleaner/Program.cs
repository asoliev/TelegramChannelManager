// See https://aka.ms/new-console-template for more information

using TL;
using WTelegram;

LoadEnvironmentFiles();

string? Config(string what) => what switch
{
    "api_id" => Environment.GetEnvironmentVariable("TELEGRAM_API_ID") ?? throw new InvalidOperationException("TELEGRAM_API_ID is not set. Configure it in process environment, .env, or .env.local."),
    "api_hash" => Environment.GetEnvironmentVariable("TELEGRAM_API_HASH") ?? throw new InvalidOperationException("TELEGRAM_API_HASH is not set. Configure it in process environment, .env, or .env.local."),
    "phone_number" => Environment.GetEnvironmentVariable("TELEGRAM_PHONE") ?? throw new InvalidOperationException("TELEGRAM_PHONE is not set. Configure it in process environment, .env, or .env.local."),
    _ => null
};

await using var client = new Client(Config);
await client.LoginUserIfNeeded();

// Получаем все диалоги (чаты, каналы, группы)
var dialogs = await client.Messages_GetAllDialogs();

// Получаем список фильтров (папок), чтобы найти архив
var filters = await client.Messages_GetDialogFilters();
var archiveFilter = filters.filters.FirstOrDefault(f => f is DialogFilter df && (df.Title?.ToString() == "Archived" || df.ID == 1));

// Сохраняем ссылки на архивированные каналы
await using var writer = new StreamWriter("archived_channels_links.txt");

foreach (var chat in dialogs.chats.Values)
{
    if (chat is Channel channel)
    {
        // Проверяем, находится ли канал в архиве
        bool isArchived = archiveFilter is DialogFilter df && df.pinned_peers?.Any(p => p.ID == channel.ID) == true;

        if (isArchived)
        {
            string link = channel.username != null
                ? $"https://t.me/{channel.username}"
                : $"ID: {channel.id} (приватный канал)";
            await writer.WriteLineAsync($"{channel.title}: {link}");
            Console.WriteLine($"Архивированный канал: {channel.title} — {link}");
            // Удаление (выход из канала)
            //await client.LeaveChannel(channel);
            //Console.WriteLine($"Сохранено и удалено: {channel.title}");
        }
    }
}
Console.WriteLine("Hello, World!");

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
