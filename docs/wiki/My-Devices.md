# My devices

Pair two computers on the same local network to share the clipboard, your desktop pet, and music beats.

Both computers need version **2.0.0** and must be on the same local network. The community edition links 2 computers, including this one.

## How to pair

1. Open **My devices** on both computers and turn on **Connect my devices**.
2. On the first computer, click **Show code**. A six-digit code and the computer’s local address appear.
3. On the second computer, pick the first computer under **Computer to pair**.
4. Type the six digits under **Six-digit pairing code** and click **Pair**.
5. If the other computer does not show up, tick **Enter an address manually**, type the IPv4 address shown there (for example `192.168.0.10`), and click **Pair**. The port rarely needs changing.

After pairing, the two computers reconnect on their own, including after sleep. To link a different computer, click **Unpair** first.

If you updated from 1.12 or earlier, pair the two computers once more.

## Shared features

Each switch below works only when it is turned on at **both** computers:

| Switch | What it does |
|---|---|
| Clipboard | Shares copied text and pictures |
| Pet follows you | Moves one desktop pet to whichever computer you use |
| Listen together | Makes the pet on one computer dance to music on the other |

## Clipboard

- Shares text and pictures.
- Only items copied after both sides turned **Clipboard** on are shared.
- Items copied while the other computer is offline arrive once it reconnects.
- Clearing the list on this computer does not clear the other one.
- History is saved to disk only if you turn that option on.
- **Note**: there is no filter for passwords. Turn **Clipboard** off before copying passwords or secrets.

## Pet follows you

- You keep one pet and one save. It lives on one computer at a time.
- After about 12 seconds of use on the other computer, the pet walks over. It moves at most once a minute.
- The first time you turn this on, choose which pet stays. The other save is backed up automatically.
- Bedtime, music, and reminder settings stay on each computer.
- If the other computer is turned off, click **Bring pet here** to continue from the last save on this one. Any newer progress over there is backed up separately when it returns.

## Listen together

- Play music on one computer and the pet on the other dances to it.
- Only beat, tempo, mood, and energy are sent. Sound and song names are never sent.
- A favourite song is not recognised from the other computer.

## Share your mouse and keyboard

**My devices** includes a shortcut to Microsoft PowerToys. If it is not installed, click **Find PowerToys in the software center**.

Once installed, open PowerToys and turn on **Mouse Without Borders**. Both computers need the same PowerToys version, and pairing for mouse and keyboard is done inside PowerToys.

## Privacy

The connection is encrypted and goes directly from computer to computer. Nothing passes through a server.

## When it does not work

Check these in order:

1. **Private network**: make sure both computers use a Private network profile in Windows.
2. **Firewall**: click **Allow in firewall** on the **My devices** page. Windows will ask for administrator rights. The button also helps if you once chose **Cancel** in Windows' own firewall prompt.
3. **Guest Wi-Fi**: guest networks often isolate devices from each other. Switch both computers to your regular network.
4. **VPN**: a VPN can block local connections. Try turning it off briefly.
5. **Version and limit**: confirm both computers run 2.0.0 and that neither is already paired with another computer.
