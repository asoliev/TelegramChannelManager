# TelegramChannelManager

A .NET console app for analyzing Telegram channels and preparing return-link reports. It is read-only: it does not leave channels or send messages.

## What it does

- Analyze one channel: count accessible posts and find repeated text/captions in one history scan.
- Optionally export archived/non-archived channel links and an activity report.
- Show the signed-in account and Telegram-reported session details.

Analysis only covers history available to the account. Duplicate matching is based on normalized text/captions, not media contents. See [Usage and safety](docs/usage-and-safety.md) for report details, session handling, and cleanup precautions.

## Requirements

- .NET 11 SDK or newer.
- Telegram API credentials from [my.telegram.org](https://my.telegram.org).

## Configure

Copy `.env.example` to `.env.local` and set `TELEGRAM_API_ID` and `TELEGRAM_API_HASH`. `TELEGRAM_PHONE` is optional; if omitted, the app asks for it when a new login is needed. Process environment variables override `.env.local`, which overrides `.env`.

Optionally set `TELEGRAM_DEVICE_NAME` to label this app in Telegram's Devices list. Avoid including personal or sensitive information.

## Build and run

```sh
dotnet build TelegramChannelManager.slnx
dotnet run --project src/TelegramChannelManager.Cli/TelegramChannelManager.Cli.csproj
```

Sign-in happens before the menu. Choose channel analysis, optional list/report export, or exit. Reports are saved under the user's local application-data directory at `TelegramChannelManager/Reports`, outside the repository.

## Documentation

- [Usage and safety](docs/usage-and-safety.md): reports, authentication/session behavior, logs, and future cleanup safeguards.
