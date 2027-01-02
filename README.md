# TelegramChannelManager

A console application for interactively analyzing specific Telegram channels and preparing links for possible future rejoining.

## Implemented

- Authenticates with WTelegramClient using process environment variables and `.env` / `.env.local` files.
- Starts with an interactive menu instead of exporting all channels immediately. Analyze a selected channel to get its post count and find repeated text/captions in one history scan, or optionally export channel lists and activity reports.
- Loads dialogs separately from Telegram's main folder (`folder_id: 0`) and standard Archive folder (`folder_id: 1`) when needed.
- Authentication happens before the menu because a signed-in account is required for every menu action. Displays the Telegram account name/username after successful login, then queries Telegram for the server-reported session TTL and current session's creation/last-active dates. At startup, reports whether a saved session exists and when it was last modified. Telegram validates the saved authorization during connection; if Telegram rejects it as expired or revoked, the CLI reports that the user should sign in again. A missing saved session prompts for a phone number interactively unless `TELEGRAM_PHONE` is configured. Verification code, registration name, and two-step verification prompts are interactive; no separate login/register menu item is needed.
- Channel post counts and duplicate checks operate together on a channel found in the account's main or Archive folder, scanning its accessible history once. The count includes regular posts/messages and excludes Telegram service events. Duplicate detection groups repeated normalized text/captions and displays matching post IDs; it does not compare media contents. Results only cover message history Telegram makes accessible to the account.
- Writes channels with public usernames to `non_archived_channels_links.txt` and `archived_channels_links.txt`, respectively.
- Writes channels without public usernames, including their IDs, to `non_archived_channels_without_links.txt` and `archived_channels_without_links.txt`, respectively. These lists are informational; private invite links are not requested or saved.
- Creates `channels_activity_report.csv` with each channel's folder, activity group, ID, public link when available, membership date, last message date when available, and Telegram's unread-message count.
- Uses `TELEGRAM_DEVICE_NAME` as the Telegram device label when configured (maximum 64 characters); otherwise it generates a label from the app name, OS architecture, and persistent random installation ID. This label identifies the client session for the account owner; it is descriptive metadata, not proof of who is using the account. New authorization sessions use app version `1.0.0`; the system description includes the runtime OS description and .NET version. The session is stored persistently under the user's local application-data directory (`TelegramChannelManager/WTelegram.session`) with owner-only permissions on Unix-like systems. An existing session from the older app-data directory is migrated automatically. Telegram captures device metadata at authorization time; revoke the existing session in Telegram Devices and sign in again for a changed label to appear.
- Groups activity by the last message available in the dialog: last 6 months, 6-12 months, 1+ year, or unknown. The report's `membership_date_utc` is Telegram's channel date field; for current members this may indicate when you joined, not when the channel was created.
- The unread count is Telegram's current unread-message count; it is not a count of all channel posts or a reliable measure of when you last opened the channel.
- Reports Telegram API/authentication, network, configuration, and file I/O errors to stderr and exits with a non-zero code on failure.
- Repeated message entries in Telegram's dialog response are deduplicated by channel and message ID before building the activity report.
- Prompts for the verification code on a separate console line, and writes WTelegram log messages to stderr so they do not overwrite the prompt.
- Writes timestamped, leveled application and Telegram logs to `TelegramChannelManager.log` under the user's local application-data directory. Each log file is limited to 5 MiB; when reached, it is archived with a UTC timestamp. Up to 100 log files are retained in total (active plus archives); only the oldest archives are removed after exceeding that count. Console verbosity is controlled by `TELEGRAMCHANNELMANAGER_LOG_LEVEL`: `quiet` shows errors only, `normal` (default) shows warnings, errors, and summaries, and `debug` shows all levels.
- Prints progress, output file locations, and summary counts; individual channel names, links, and IDs are not printed to the console.
- Does not leave channels or send messages to Telegram.

## Repository naming

The recommended GitHub repository name is `TelegramChannelManager`. Renaming the GitHub repository is a separate operation in repository settings; this local checkout continues using its configured remote until that is changed.

## Planned

- Investigate whether invite links can be safely retrieved and stored for private channels without public usernames.
- Add a cleanup mode that leaves only channels whose return links were saved beforehand; skip every channel without a saved link. The first run remains analysis-only.
- Require confirmation before leaving channels, and keep per-channel results so partial runs can be reviewed or resumed.
- Optionally send the report or file to a configured Telegram chat. For now, the output files can be sent manually.
- Expand the inventory to groups and other dialog types if needed.

## Recommended cleanup workflow

1. Run the analysis to create separate linked and linkless lists for archived and non-archived channels.
2. Review the lists and keep a backup of the generated files.
3. In a future cleanup run, consider only channels whose return links are already present in the saved link list.
4. Skip every channel without a saved link. Channels without public usernames are listed separately for review; private invite-link handling is a later phase.
5. Before leaving any selected channel, show the candidates and request explicit confirmation. Sending the lists to Telegram is optional and can be done manually.

## Requirements

- .NET 11 SDK or newer.
- Telegram API credentials from [my.telegram.org](https://my.telegram.org).

## Configuration

Copy the template and fill in your credentials:

```sh
cp .env.example .env.local
```

Set `TELEGRAM_API_ID`, `TELEGRAM_API_HASH`, and `TELEGRAM_PHONE`. `.env.local` is ignored by Git. Precedence is process environment variables first, followed by `.env.local`, then `.env`.

Optionally set `TELEGRAM_DEVICE_NAME` to a recognizable label such as `TelegramChannelManager - Personal account`. Do not include your phone number or other sensitive information; this label is visible in Telegram's Devices list.

## Run

```sh
dotnet build
dotnet run --project src/TelegramChannelManager.Cli/TelegramChannelManager.Cli.csproj
```

The four channel lists and `channels_activity_report.csv` are written to the user's local application-data directory under `TelegramChannelManager/Reports` and replaced on each run. Back up previous output if needed. This keeps private account reports outside the repository.

## Why channel removal is risky

Leaving a channel removes it from the account. Access afterwards may depend on its public username or a valid invite link; a private channel ID alone is not enough to rejoin. Enabling leave calls by uncommenting code could therefore cause loss of access without a reliable way back. Any future leave feature must verify that a return link has been saved, exclude channels without one, and ask for explicit confirmation.

The WTelegram session file contains authentication keys and state equivalent to an active login. The application stores it at `WTelegram.session` under the user's local application-data directory (`TelegramChannelManager`), restricts Unix file permissions to the current user, and reuses it across runs. A legacy session from the previous working directory or build-output path (`src/TelegramChannelManager.Cli/bin/WTelegram.session`) is migrated automatically if the new session file does not yet exist. Its timestamp is informational only: file modification time is not a reliable proxy for Telegram's last activity or authorization expiry. Telegram's [API exposes an authorization TTL in days](https://core.telegram.org/constructor/account.authorizations) and per-session creation/activity dates through [account.getAuthorizations](https://core.telegram.org/method/account.getAuthorizations); the app displays those values after login. The API calls the TTL the session TTL but does not establish that a local file's age can be compared to it; the server remains authoritative about whether a session is valid. A local age-based cutoff should not label a session expired. Telegram Devices can be used to revoke an authorization. Do not share or commit this sensitive file.

The log file is also stored outside the repository and may contain diagnostic details. Review it before sharing. Verification codes and API credentials are not intentionally logged.

## Returning to a private channel without a link

Forwarding or saving a post does not create a rejoin link. After leaving a private channel, you may be unable to open its post or rejoin without an invite from an administrator/member. Keep a valid invite link or obtain a new invitation before leaving; this project does not currently generate private invite links.
