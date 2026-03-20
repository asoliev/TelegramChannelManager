# AGENTS.md - MyTelegramCleaner

## Project Overview
**MyTelegramCleaner** is a .NET console application that helps users manage Telegram archived channels by identifying and optionally removing them. It leverages the Telegram Client API through the WTelegramClient library to programmatically interact with Telegram accounts.

## Architecture & Core Components

### Main Application Flow
- **Entry Point**: `Program.cs` - Single-file console application with the complete implementation
- **Authentication**: Loads credentials from process environment, `.env`, and `.env.local` before creating the Telegram client
- **Telegram Client**: Initialized via `WTelegram.Client` with a Config delegate that provides credentials
- **Key Operations**:
  1. Login/authentication via `client.LoginUserIfNeeded()`
  2. Fetch all dialogs (chats, channels, groups) via `client.Messages_GetAllDialogs()`
  3. Retrieve dialog filters to identify archived chats via `client.Messages_GetDialogFilters()`
  4. Export archived channel links to `archived_channels_links.txt`
  5. Optional channel removal via commented `client.LeaveChannel()` API

### Telegram API Integration
- **Library**: WTelegramClient v4.4.2 (NuGet dependency)
- **Namespace**: `WTelegram` and `TL` (Telegram Low-level types)
- **Key Patterns**:
  - `Client` object manages connection and API calls
  - Dialogs accessed as dictionary of chats (`dialogs.chats.Values`)
  - Archive filter detection is `DialogFilter`-specific: `df.Title?.ToString() == "Archived" || df.ID == 1`
  - Archive membership is checked against `DialogFilter.pinned_peers`
  - Channel detection uses `chat is Channel channel`

## Critical Developer Workflows

### Building & Running
```bash
# Restore dependencies and build
dotnet build

# Run the application
dotnet run
```

### Authentication Setup
- Credentials are loaded from environment variables: `TELEGRAM_API_ID`, `TELEGRAM_API_HASH`, `TELEGRAM_PHONE`
- `Program.cs` auto-loads `.env` first and `.env.local` second; `.env.local` overrides `.env`
- Application throws descriptive `InvalidOperationException` if any credential is missing
- **Security**: No credentials are hardcoded in source code
- Uses null-coalescing operator (`??`) with `throw` to fail fast with clear error messages

### Output
- Results written to `archived_channels_links.txt` in the working directory
- Console logs provide real-time feedback on processed channels

## Project-Specific Conventions & Patterns

### Code Style
- **Language**: C# with nullable reference types enabled (`<Nullable>enable</Nullable>`)
- **Implicit Usings**: Enabled for standard .NET namespaces
- **Target Framework**: .NET 10.0

### API Usage Pattern
- Async/await throughout: `await client.LoginUserIfNeeded()`
- Dispose pattern with `await using` for resource cleanup
- Null-coalescing operator for optional properties: `channel.username ?? fallback`
- Ternary expressions for conditional logic

### Data Flow
```
[Telegram Client] 
  ↓ (LoginUserIfNeeded)
[Authenticate User]
  ↓ (Messages_GetAllDialogs)
[Retrieve All Dialogs]
  ↓ (Messages_GetDialogFilters)
[Identify Archive Filter]
  ↓ (Filter by Channel Type & Archive Status)
[Export Archived Channels]
  ↓ (Optional: LeaveChannel)
[Output File + Console Logs]
```

## Integration Points & External Dependencies

### External APIs
- **Telegram Bot API**: Via WTelegramClient library
- **Dialog Filters**: Custom Telegram feature to organize chats into folders (archive, custom categories)

### File I/O
- Single output file: `archived_channels_links.txt` 
- Format: `{ChannelTitle}: {PublicLink or PrivateID}`

## Development Considerations

### Known Limitations
1. **No Error Handling**: Missing try-catch for network failures, API rate limits, authentication errors
2. **Commented Deletion Logic**: `LeaveChannel()` calls are commented out; uncomment to enable removal
3. **Single Purpose**: Currently targets archived channels only; extensible for other filter types
4. **No Retry Logic**: Failed API calls don't automatically retry

### Extension Points
- Parameterize filter selection (currently hardcoded "Archived" or ID 1)
- Add configuration for output path or additional folders beyond archive
- Implement logging framework for audit trails
- Add batch operation support with progress tracking
- Support filtering by multiple criteria (channel type, size, activity)

## File Structure
```
MyTelegramCleaner/
├── MyTelegramCleaner.csproj        # Project file with NuGet dependencies
├── Program.cs                       # Single file with all logic
└── archived_channels_links.txt      # Generated output
```

## Key Dependencies
- **WTelegramClient** v4.4.2: Provides Telegram Client API access
- **.NET Runtime** 10.0: Modern C# language features and async support

