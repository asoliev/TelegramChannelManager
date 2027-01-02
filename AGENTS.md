# Developer Notes

## Purpose

Prepare return-link lists for archived and non-archived Telegram channels before considering account cleanup. The initial run is analysis-only and must not leave any channel.

## Current behavior

- `src/TelegramChannelManager.Cli/Program.cs` loads credentials from process environment, `.env`, and `.env.local`, in that precedence order (with `.env.local` overriding `.env`).
- It requests dialogs separately from Telegram's main folder (`folder_id: 0`) and Archive folder (`folder_id: 1`), then filters channels from each result.
- Main-folder channels with public usernames are written to `non_archived_channels_links.txt`; those without public usernames are written with IDs to `non_archived_channels_without_links.txt`.
- Archived channels with public usernames are written to `archived_channels_links.txt`; those without public usernames are written with IDs to `archived_channels_without_links.txt`. No private invite links are requested in this phase.
- `channels_activity_report.csv` contains folder, activity group, channel name/ID/link, Telegram's membership date field, last available message date, and unread-message count. Membership date must not be described as channel creation date for current members. Unread count is Telegram's current unread-message count, not a count of all posts or a reliable last-opened timestamp.
- All generated reports are written under the user's local application-data directory in `TelegramChannelManager/Reports`, outside the repository.
- New sessions use `TELEGRAM_DEVICE_NAME` when set (up to 64 characters), otherwise a generated label from architecture and a persistent random installation ID; app version is `1.0.0` and the system description includes OS/.NET details. The label is descriptive, not account identity verification. The session is persisted in the user's local application-data directory, with owner-only Unix permissions; migrate a prior session from the old app-data or build directory if present.
- Verification-code prompts are printed on a separate line. Application and WTelegram logs are timestamped and leveled in a persistent local log file; each file is limited to 5 MiB and up to 100 active/archive log files are retained, pruning only the oldest archives over the limit. Console verbosity is controlled by `TELEGRAMCHANNELMANAGER_LOG_LEVEL` (`quiet`, `normal`, `debug`). Do not log verification codes or credentials.
- Deduplicate dialog messages by `(channel ID, message ID)` before lookup because Telegram may include duplicate entries.
- The console reports progress, output file locations, and summary counts; individual channel names, links, and IDs are not printed.
- Failures in Telegram RPC/auth, sockets/network, configuration, and file I/O are reported to stderr; process exit code is non-zero.
- No channel leave operation or Telegram message sending is performed.

## Safety requirements for future cleanup

Never leave a channel unless a usable return link has already been saved. Skip channels without a link, including private channels until their invite-link workflow has been designed. Show the candidates and require explicit confirmation. Persist per-channel outcomes so a partial run can be understood and safely resumed. Do not rely on `DialogFilter.pinned_peers` as folder membership; fetch the dialogs by folder ID instead.

Cleanup sequence: first run is report-only; manually review and back up the file; a later cleanup run may consider only channels whose return links already exist in the saved list. Channels without links are skipped. Sending the file to Telegram is optional and can remain a manual step.

## Build and run

```sh
dotnet build TelegramChannelManager.slnx
dotnet run --project src/TelegramChannelManager.Cli/TelegramChannelManager.Cli.csproj
```

Target framework and WTelegramClient version are configured in `src/TelegramChannelManager.Cli/TelegramChannelManager.Cli.csproj`.

## Code change review

- After every code change, review the complete final diff for correctness, edge cases, error handling, security/privacy, and consistency with related call sites before considering the task complete.
- Run the smallest relevant build or tests after making fixes. If review finds an issue, fix it and repeat the review and validation.
- For non-trivial changes, use the Code Review workflow as an additional independent pass; it is read-only, so address its actionable findings in the implementation and validate again. A review pass reduces risk but does not guarantee that every defect is found.

The GitHub repository is currently `asoliev/MyTelegramCleaner`; the recommended repository name is `TelegramChannelManager`. Rename the remote repository in GitHub settings before changing the local `origin` URL.
