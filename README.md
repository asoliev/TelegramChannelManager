# MyTelegramCleaner

A .NET console application to identify and manage archived channels in your Telegram account.

## Features

- 🔍 **Scan All Archived Channels**: Automatically discovers all channels in your Telegram "Archived" folder
- 📝 **Export Channel List**: Saves channel names and links to `archived_channels_links.txt`
- 🗑️ **Optional Cleanup**: Leave/remove archived channels from your account (can be enabled by uncommenting code)
- 🔐 **Direct API Access**: Uses WTelegramClient for secure Telegram Client API integration

## Prerequisites

- [.NET 10.0 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) or later
- A Telegram account
- Telegram API credentials from [my.telegram.org](https://my.telegram.org)
  - `api_id`: Your application's API identifier
  - `api_hash`: Your application's API hash
  - Phone number associated with your Telegram account

## Installation & Setup

### 1. Clone the Repository
```bash
git clone <repository-url>
cd MyTelegramCleaner
```

### 2. Set Environment Variables

The application automatically loads credentials from `.env` and `.env.local` at startup.

#### Option A: Using `.env.local` (Recommended for local secrets)

1. Copy the template:
```bash
cp .env.example .env.local
```

2. Edit `.env.local` with your credentials:
```dotenv
TELEGRAM_API_ID=your_api_id
TELEGRAM_API_HASH=your_api_hash
TELEGRAM_PHONE=+1234567890
```

3. Run the app normally:
```bash
dotnet run
```

#### Option B: Using `.env` for shared defaults

Use `.env` when you want non-secret or team-shared defaults, and keep real credentials in `.env.local`.
When both files exist, `.env.local` overrides `.env`.

```dotenv
# .env
TELEGRAM_API_ID=shared_default_if_needed
```

#### Option C: Direct Environment Variables

**macOS/Linux (bash/zsh):**
```bash
export TELEGRAM_API_ID="your_api_id"
export TELEGRAM_API_HASH="your_api_hash"
export TELEGRAM_PHONE="+1234567890"
dotnet run
```

**Windows (PowerShell):**
```powershell
$env:TELEGRAM_API_ID = "your_api_id"
$env:TELEGRAM_API_HASH = "your_api_hash"
$env:TELEGRAM_PHONE = "+1234567890"
dotnet run
```

**Windows (Command Prompt):**
```cmd
set TELEGRAM_API_ID=your_api_id
set TELEGRAM_API_HASH=your_api_hash
set TELEGRAM_PHONE=+1234567890
dotnet run
```

#### File Purpose Reference
- **`.env.example`**: Template for developers (safe to commit)
- **`.env`**: Optional shared defaults loaded automatically
- **`.env.local`**: Your local credentials and overrides (in `.gitignore`, NOT committed)

#### Precedence
1. Existing process environment variables
2. `.env.local`
3. `.env`

Get your credentials from [my.telegram.org](https://my.telegram.org)

### 3. Build the Project
```bash
dotnet build
```

## Usage

### Run the Application
```bash
dotnet run
```

### What Happens
1. **Authentication**: The app connects to Telegram and logs in with your credentials
2. **Scanning**: Fetches all your dialogs (chats, channels, groups)
3. **Filtering**: Identifies channels in your "Archived" folder
4. **Export**: Saves a list of archived channels to `archived_channels_links.txt`
5. **Output**: Displays each archived channel in the console

### Example Output
```
Архивированный канал: MyOldChannel — https://t.me/myoldchannel
Архивированный канал: PrivateChannel — ID: 1234567890 (приватный канал)
```

Output file (`archived_channels_links.txt`):
```
MyOldChannel: https://t.me/myoldchannel
PrivateChannel: ID: 1234567890 (приватный канал)
```

## Advanced Usage

### Enable Channel Removal
To automatically leave/remove archived channels, uncomment the following lines in `Program.cs`:

```csharp
//await client.LeaveChannel(channel);
//Console.WriteLine($"Сохранено и удалено: {channel.title}");
```

Change to:
```csharp
await client.LeaveChannel(channel);
Console.WriteLine($"Сохранено и удалено: {channel.title}");
```

**⚠️ Warning**: This action is permanent and cannot be undone. Use with caution!

## ⚠️ Security Notes

**Current Implementation** ✅:
- API credentials are loaded from environment variables
- Credentials are **never stored** in source code
- Application will fail fast with clear error messages if credentials are missing
- Safe for version control and collaborative development

**Best Practices Applied**:
- ✅ Environment variables for sensitive data
- ✅ Null-coalescing with meaningful error messages
- ✅ `.env` file support (use with `.gitignore`)

**Additional Security Recommendations**:
- Add `.env` to `.gitignore` to prevent accidental commits:
  ```bash
  echo ".env" >> .gitignore
  ```
- Use a `.env.example` file as a template for other developers
- In production, use secure secret management systems (AWS Secrets Manager, Azure Key Vault, etc.)
- Rotate API credentials regularly if compromised

## Limitations

- Only processes channels (not groups or regular chats)
- Excludes supergroups/megagroups
- Targets the "Archived" filter specifically (ID: 1)
- No error handling for network failures or rate limits
- Single-purpose tool (focused on archived channels)

## Future Enhancements

- [ ] Configuration file support for credentials
- [ ] Custom filter selection (process other folders)
- [ ] Batch operations with progress tracking
- [ ] Error handling and retry logic
- [ ] Logging framework for audit trails
- [ ] Multi-criteria filtering (by activity, size, type)

## Troubleshooting

### Authentication Fails
- Verify your API credentials at [my.telegram.org](https://my.telegram.org)
- Ensure your phone number format is correct (include country code, e.g., `+1234567890`)
- Check internet connection

### No Channels Found
- Verify you have archived channels in your Telegram account
- Ensure "Archived" folder exists
- Try manually archiving a test channel and run again

### Application Crashes
- Check console output for error messages
- Verify .NET 10.0 is installed: `dotnet --version`
- Rebuild the project: `dotnet clean && dotnet build`

## Project Structure

```
MyTelegramCleaner/
├── MyTelegramCleaner.csproj        # Project configuration with NuGet packages
├── Program.cs                       # Single-file application logic
└── archived_channels_links.txt      # Generated output (created on first run)
```

## Dependencies

- **WTelegramClient** v4.4.2 - Telegram Client API wrapper for .NET
- **.NET 10.0** - Modern C# runtime

## License

[Add your license here, e.g., MIT, GPL, etc.]

## Support

For issues or questions:
1. Check the [Troubleshooting](#troubleshooting) section
2. Review the [AGENTS.md](AGENTS.md) file for technical details (for developers)
3. Open an issue on GitHub

## Language Support

This application includes Russian language comments and output. You can customize console messages in `Program.cs` as needed.

---

**Last Updated**: March 2026  
**Status**: Active Development

