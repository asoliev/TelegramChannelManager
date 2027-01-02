# Usage and safety

## Channel analysis

The menu can analyze one channel from the main or Archive folder using its `@username`, public Telegram link, exact title, or numeric channel ID. It scans accessible history once to count regular messages/posts and identify repeated normalized text or captions. Telegram service events are excluded from the count; media contents are not compared. Very large histories can take time, and results are limited to messages Telegram makes accessible to the account.

## Optional reports

List/report export writes these files under the user's local application-data directory in `TelegramChannelManager/Reports`:

- `non_archived_channels_links.txt` and `archived_channels_links.txt` for channels with public usernames.
- `non_archived_channels_without_links.txt` and `archived_channels_without_links.txt` for channels without public usernames; these files contain IDs, not invite links.
- `channels_activity_report.csv` with folder, activity group, title, channel ID/link, membership date, last available message date, and unread-message count.

The membership date is Telegram's channel date field; for current members it can mean when you joined, not when the channel was created. Unread count is Telegram's current unread-message count, not the total posts or a reliable last-opened timestamp. The report uses the latest dialog message available and groups activity as last 6 months, 6–12 months, 1+ year, or unknown. Files are replaced on each export, so back up reports you want to keep.

## Authentication and session file

Authentication occurs before the menu. The app displays the account name/username after login and reports whether a saved session exists. When Telegram requests it, phone, verification code, registration name, and two-step verification password are prompted interactively.

The WTelegram `WTelegram.session` file contains authentication keys and state equivalent to an active login. The app stores it under the user's local application-data directory (`TelegramChannelManager`), restricts Unix permissions to the current user, and reuses it across runs. A legacy session from the previous working directory or build output (`src/TelegramChannelManager.Cli/bin/WTelegram.session`) is migrated if no new session exists. Do not share or commit this sensitive file.

The app shows the local session file's modification time, but does not use it to predict expiry. Telegram validates the authorization during connection; if rejected as expired or revoked, sign in again. After login, the app also displays the server-reported session TTL and current session's creation/last-active dates from [Telegram's authorization API](https://core.telegram.org/method/account.getAuthorizations). The TTL is server-provided and must not be treated as a simple local-file age cutoff. Use Telegram Devices to review or revoke sessions. Device label and system metadata are recorded by Telegram when the session is authorized; changing the configured label requires revoking and signing in again.

## Logs and privacy

Timestamped application and WTelegram logs are stored as `TelegramChannelManager.log` under local application data. Files rotate at 5 MiB, with up to 100 active/archive files retained. `TELEGRAMCHANNELMANAGER_LOG_LEVEL` accepts `quiet`, `normal` (default), or `debug`. Logs may contain diagnostic details; review before sharing. Verification codes and credentials are not intentionally logged.

## Cleanup safety

This app currently does not leave channels or send Telegram messages. Leaving a channel can permanently lose access, especially for private channels without a valid invite link. Any future cleanup feature must:

1. Remain report-only on its first run; manually review and back up saved links.
2. Consider only channels with a usable return link already saved; skip all others.
3. Show candidates and require explicit confirmation before leaving.
4. Persist per-channel outcomes so partial runs can be understood and resumed safely.

Private invite-link handling is not implemented. Sending reports to Telegram remains a manual, optional step.
