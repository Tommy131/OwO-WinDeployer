# My devices

Pair two computers on the same local network to share the clipboard, your desktop pet, files, keyboard, and mouse.

Both computers need version **2.0.0** and must be on the same local network. The community edition links 2 computers, including this one.

## How to pair

1. Open **My devices** on both computers and turn on **Connect my devices**.
2. On the first computer, click **Show code**. A six-digit code and the computer’s local address appear.
3. On the second computer, pick the first computer under **Computer to pair**.
4. Type the six digits under **Six-digit pairing code** and click **Pair**.
5. If the other computer does not show up, tick **Enter an address manually**, type the IPv4 address shown there (for example `192.168.0.10`), and click **Pair**. The port rarely needs changing.

After pairing, the two computers reconnect on their own, including after sleep. To link a different computer, click **Unpair** first.

If you updated from 1.12 or earlier, pair the two computers once more.

## Connection state

The top of the page, the sidebar, and the bottom of the window show whether the other computer is connected, reconnecting, or offline. When it is offline you see when it was last online and can click **Try now**. With **Tell me when the connection drops and returns** on, you get a notice after 10 seconds without a connection and another one when it is back.

## Shared features

Each switch works only when it is turned on at **both** computers:

| Switch | What it does |
|---|---|
| Clipboard | Shares copied text and pictures and can optionally share files |
| Picture and nickname | Syncs your sidebar picture and nickname. Off by default. |
| Pet follows you | Moves one desktop pet to whichever computer you use and keeps both pet houses the same |
| Listen together | Makes the pet on one computer dance to music on the other and tells you what is playing |
| File sharing | Sends files and folders straight to the other computer |
| Show typing on each other’s screens | Shows what you type on one computer live on the other |
| Allow keyboard and mouse sharing | Lets one keyboard and mouse control both computers |

Turn **Picture and nickname** on at both PCs to sync offline changes after reconnecting, including removing the picture or clearing the nickname. When both PCs have edits, the newer edit wins.

## Clipboard

- After both sides turn **Clipboard** on, copied text and pictures are shared. Text and pictures copied while the other PC is offline arrive once it reconnects.
- Clearing the list on this computer does not clear the other one.
- History is saved to disk only if you turn that option on.
- On both PCs, allow **Clipboard** and **Files** and enable **Share copied files** under **Clipboard Sync → Settings** (off by default). The copying PC chooses when to send.
- **Send on paste (default).** Copy in File Explorer and press Ctrl+V on the other PC while both are online. File Explorer handles progress, cancellation, and name conflicts.
  When both PCs support paste history, each paste appears in **My Devices → Files** on both PCs.
- **Send on copy.** Copy to start sending to a `Clipboard-…` folder under the receive folder, check progress in **My Devices → Files**, and paste once the transfer finishes. Batches with relative paths longer than 259 characters use this mode automatically.
- **Note**: there is no filter for passwords. Turn **Clipboard** off before copying passwords or secrets.

## Pet follows you

- The pet is on one computer at a time. The chosen pet, names, diary, snacks, and habits such as bedtime are the same on both within seconds.
- It goes where you type: a few quick letters bring it over at once. Both computers must allow key sensing for this. Without typing, it comes after about 12 seconds of use, at most once a minute.
- Pets that fly fly over, diggers take a tunnel, and climbers climb.
- Right-click the pet to send it to the other desktop or call it back.
- With keyboard and mouse sharing on, you can grab the pet, drag it past the edge of the screen, and drop it on the other computer. The same mouse can bring it back.
- A pet you can see does not leave by itself for a computer where the desktop pet is hidden. Calling it from the menu still works.
- The first time, you choose which pets to keep. A pet that exists on both computers can be put together, with both diaries. Saves you do not pick are backed up and can be brought back.
- If the other computer is turned off, click **Bring pet here** to carry on. When it returns, the progress from both computers is merged automatically.

## Listen together

- Play music on one computer and the pet on the other puts on headphones, dances, and says which song is playing. **My devices** shows the title and artist too.
- The pet has to be on the computer in front of you to dance to the other one.
- Beat, tempo, mood, energy, and the title and artist from the player are sent. Sound is never sent.
- A favourite song is not recognised from the other computer.

## Send files

- Drop files or folders on the **Send files** card, paste them, or click **Choose files** or **Choose folder**. In the FTP client you can right-click a local file to send it.
- Received files go to **OwO Received Files** in Downloads unless you choose another folder. A file with the same name is never overwritten.
- After a lost connection, the transfer continues where it stopped and is checked at the end.
- If the sending PC cannot reach the other one directly (a VPN in between, for example), it asks the other PC to connect back. If neither way works, the transfer list says so.
- Received files are marked as coming from another computer, so Windows may ask once more before it runs a program.

## Show typing on each other’s screens

- With this on at both computers, text you type on one appears on the other, in any language. For Chinese you see the characters you picked. The text disappears after about 6 seconds and can be copied.
- **What is sent**: the text you type on this computer. It is encrypted, goes only to the paired computer, and is neither saved nor logged.
- **What is not sent**: password fields, common password managers, terminals, remote desktop windows, and pasted text.
- Some programs do not mark their password fields, so the app cannot recognise them. Click **Sharing typing · Pause** on the screen before you type anything private.

## Share keyboard and mouse

1. Turn on **Allow keyboard and mouse sharing** at both computers.
2. In the picture, drag the screen of the other computer to where it really stands: left, right, above, or below. The arrow keys work too.
3. Push the pointer past that edge of the screen. Pointer and keyboard are now on the other computer. Push back to return.

- Press Esc three times quickly, or Ctrl+Alt+F12, to return at any time. The shortcut can be changed.
- If the connection drops, keyboard and mouse are back after about three seconds. Nothing has to be set up again afterwards. A short pause in the network does not end sharing.
- Using the mouse or keyboard of the computer being controlled ends sharing, and that computer is yours again.
- If sharing ends by itself, the reason is in the app's log.
- While an app is full screen, the pointer stays here unless you change that.
- The lock screen, Windows permission prompts, and apps running as administrator cannot be controlled. This is a Windows limit.
- PowerToys is not needed. If Mouse Without Borders is running, close it first because the two interfere.

## Privacy

The connection is encrypted and goes directly from computer to computer. Nothing passes through a server. It uses the certificates confirmed during pairing, so others on the network cannot read it.

Pair only with a computer you trust. With keyboard and mouse sharing on, the other computer can be used to control this one as if someone sat in front of it.

## When it does not work

Check these in order:

1. **Private network**: make sure both computers use a Private network profile in Windows.
2. **Firewall**: click **Allow in firewall** on the **My devices** page. Windows will ask for administrator rights. The button also helps if you once chose **Cancel** in Windows' own firewall prompt.
3. **Guest Wi-Fi**: guest networks often isolate devices from each other. Switch both computers to your regular network.
4. **VPN**: a VPN can block local connections. Try turning it off briefly.
5. **Version and limit**: confirm both computers run 2.0.0 and that neither is already paired with another computer.
