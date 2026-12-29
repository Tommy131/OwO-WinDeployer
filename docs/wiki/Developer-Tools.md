# Developer tools and toolbox

Apart from the toolbox pages, these appear at the "Development & operations" level.

## Terminal
ConPTY pseudo-console for PowerShell / cmd / WSL / ssh / vim, with tabs and named sessions.

- Drag to select, double-click for a word. Ctrl+Shift+C copies; Ctrl+C copies while something is selected and interrupts otherwise. Pasting several lines asks first.
- “Clear” only clears the picture and never runs a half-typed command. Ctrl+Shift+Esc leaves the terminal, Ctrl+K opens the search.
- The hacker colours, CRT and code rain are off by default; turn them on in the settings.

## FTP server and client
A built-in FTP/FTPS server (users and permission groups, self-signed certificate generated for you). The client speaks SFTP, FTPS and FTP and connects to several servers at once, with drag and drop, batch transfers and server-to-server copy, also between different protocols.

- “+” at the top right of a pane opens the connection dialog, where you create, save and delete connections. Double-click a saved one to log in.
- Saved connections can be sorted into groups: drag a connection onto a group to move it, hold Ctrl to copy it. The context menu clones a connection and renames or deletes a group. The list in a pane without a server works the same way.
- While a server is connected, its name is shown at the bottom left of the window. Hover for the address, encryption and current folder; click to return to the FTP page.
- Right-click a file, then press a letter: O open, E show in Explorer (local side only), T send to the other side, N new folder, R rename, D delete. The letters are shown at the right of the menu; the menu of the connection list has them too. They also work with an input method switched on.
- SFTP logs in with a password or a private key file. The first connection shows the fingerprint of the host key: compare it with the one from the server's administrator before you trust it. You are asked again if it changes.
- FTPS pins the certificate fingerprint on first connect and asks when it changes.
- When a folder is transferred, linked folders and special files inside it are skipped and noted in the protocol log. Open the link to transfer its content. Deleting a link never touches what it points to.
- Files of 1 MB and more can be continued after a cancel or a lost connection: transfer the same file again. If the source has changed, it starts over.
- When a file already exists, you see the size and time of both and decide for each: overwrite, skip, keep both, or only replace older ones.
- The settings of the server are saved as you change them; a wrong value is pointed out at once and not saved. The server tab shows the address and port to use on other computers.
- Besides the home folder, the server can mount more folders. Example: the home is `D:\Share` and `E:\Movies` is mounted as `movies`; after login both are visible. Each mount can be read-only.
- The built-in server offers FTP/FTPS only. To let others reach this computer over SFTP, enable the OpenSSH server of Windows.

## Clipboard sync
Clipboard sync now connects through **My devices** to share text and pictures between two paired computers. See [My devices](My-Devices) for pairing, switches, and troubleshooting.

## Remote desktop
Saved remote desktop connections. Each one has a type:

| Type | For | Opened with |
|---|---|---|
| Ubuntu GNOME | Ubuntu's built-in remote login | Windows Remote Desktop |
| Windows | Windows with Remote Desktop turned on | Windows Remote Desktop |
| Other Linux | xrdp, KDE | Windows Remote Desktop |
| VNC | macOS, Linux with VNC only | TigerVNC or TightVNC; if neither is installed, the page takes you to the installer |

RDP passwords are kept in Windows Credential Manager. For VNC the viewer asks for the password and the app stores none. VNC itself is not encrypted: use it only on a trusted network, a VPN or a tunnel.

The GNOME server does not support drive or USB redirection yet; to hand a USB device to a remote Linux, the page offers a usbipd-win route.

## Cloudflare DDNS
Manage DNS records and update an A record when the public IP changes. The API token is stored with DPAPI encryption.

## Service config / WSL / Advanced tools
nginx / Apache / Tomcat configuration and virtual hosts; install, start, stop, back up and uninstall WSL distributions, or WSL itself; environment health check, catalog validation, DSC export, offline kit.

## Toolbox (reachable with Ctrl+K at any level)
| Tool | Notes |
|---|---|
| Network tools | Ping, TCP/UDP performance, site security check, port scan. Use only on targets you are allowed to test |
| String tools | Base64, URL, JSON, UUID, hash, passwords |
| Typing test | Chinese, English, German |
| AI quotas | What is left of Claude Code, Codex, Antigravity, DeepSeek, Kimi and OpenRouter: green from 51%, yellow 20–50%, red at 19% or less. The desktop pet can watch them and tell you when one runs low |
| Quick launch | Your own list of apps, files, sites and commands, with a desktop widget |

## Keyboard widget and pets
A pet on the desktop types along with you and shows Caps / Num / Scroll Lock. Off by default and asks before turning on; keys are never stored, logged or sent. Right-click it to open any page. See [Desktop pets](Desktop-Pet).
