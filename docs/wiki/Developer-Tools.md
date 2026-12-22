# Developer tools and toolbox

Apart from the toolbox pages, these appear at the "Development & operations" level.

## Terminal
ConPTY pseudo-console for PowerShell / cmd / WSL / ssh / vim, with tabs and named sessions.

## FTP server and client
A built-in FTP/FTPS server (users and permission groups, self-signed certificate generated for you). The client connects to several servers at once, with drag and drop, batch transfers and server-to-server copy. The certificate fingerprint is pinned on first connect and a changed one is refused.

## Clipboard sync
Two machines on the same LAN share text and images. One shows a 6-digit PIN, the other enters it; the link is then encrypted with AES-256-GCM. This edition allows 2 devices.

## GNOME remote desktop
Saved Ubuntu GNOME RDP connections, with passwords in Windows Credential Manager. The GNOME server does not support drive or USB redirection yet; to hand a USB device to a remote Linux, the page offers a usbipd-win route.

## Cloudflare DDNS
Manage DNS records and update an A record when the public IP changes. The API token is stored with DPAPI encryption.

## Service config / WSL / Advanced tools
nginx / Apache / Tomcat configuration and virtual hosts; install, start, stop and back up WSL distributions; environment health check, catalog validation, DSC export, offline kit.

## Toolbox (reachable with Ctrl+K at any level)
| Tool | Notes |
|---|---|
| Network tools | Ping, TCP/UDP performance, site security check, port scan. Use only on targets you are allowed to test |
| String tools | Base64, URL, JSON, UUID, hash, passwords |
| Typing test | Chinese, English, German |
| AI quotas | What is left of Claude Code, Codex, DeepSeek, Kimi and OpenRouter: green from 51%, yellow 20–50%, red at 19% or less |
| Quick launch | Your own list of apps, files, sites and commands, with a desktop widget |

## Keyboard widget and pets
A pet on the desktop types along with you and shows Caps / Num / Scroll Lock. Off by default and asks before turning on; keys are never stored, logged or sent. Right-click it to open any page. See [Desktop pets](Desktop-Pet).
