# MyDeck guide

How to install, connect and use MyDeck. For a quick look, see the [README](../README.md).

- [What you need](#what-you-need)
- [Install](#install)
- [Everyday use](#everyday-use)
- [When something doesn't work](#when-something-doesnt-work)
- [Editing the deck](#editing-the-deck)
- [Connecting other apps](#connecting-other-apps)
- [Plugins](#plugins)
- [Security](#security)
- [Updates](#updates)
- [Backups and removing MyDeck](#backups-and-removing-mydeck)
- [Building from source](#building-from-source)

## What you need

- A 64-bit Windows 10 (version 2004 or newer) or Windows 11 PC
- An Android tablet or phone running Android 5.1 or newer
- Both on the same local network. The PC can be on a cable and the tablet on Wi-Fi.

## Install

### On the PC

1. Download [`MyDeck-Setup.exe`](https://github.com/harun-mutlu/MyDeck/releases/latest/download/MyDeck-Setup.exe) and open it.
2. MyDeck isn't code-signed, so Windows may say "Windows protected your PC". Click **More info**, then **Run anyway**.
3. Accept the license and click through. MyDeck installs for your Windows user only.
4. When MyDeck starts, Windows Firewall may ask about network access. Allow it on **private networks**. Without this the tablet can't reach the PC.

If you'd rather not run an installer, download `MyDeck-win-x64.zip` from the [latest release](https://github.com/harun-mutlu/MyDeck/releases/latest), unzip it into a folder and run `MyDeck.exe`. It updates itself like the installed version and keeps its settings in the same place.

### On the tablet

1. Look at the MyDeck window on the PC. It shows an address like `http://192.168.1.20:47802`.

   ![The MyDeck window on the PC with the address for the tablet near the top](window.webp)

   If there are several, start with the one whose first three numbers match the tablet's own IP address.
2. Type that address into the tablet's browser, starting with `http://`, and download the app.
3. Open the downloaded file. Android asks you to allow installs from the browser, or from "unknown sources" on older versions. MyDeck isn't on Google Play, so Play Protect may show a warning as well.
4. Open MyDeck. It looks for the PC by itself.
5. Both screens show a code. If the codes are the same, press **The codes match** on the PC and **Yes, the same** on the tablet. You have two minutes; after that a new code appears.
6. Android asks for the "device admin" permission. MyDeck uses it for one thing, turning the tablet's screen off while the PC is idle or off. You can say no and everything else still works, but it asks again the next time the app starts.

You only pair once. From then on the tablet connects whenever MyDeck is open on both.

## Everyday use

MyDeck starts with Windows and waits in the tray, next to the clock. Closing its window doesn't stop it. Double-click the tray icon to open the window again, or right-click it and pick **Quit** to stop MyDeck. The gear in the main window opens **Settings**, where you can turn off **Start with Windows**.

The tablet's screen stays on while you use the PC. By default it turns off after 10 minutes without mouse or keyboard input, or one minute after the PC shuts down or the connection drops. This needs the permission from the last install step. It wakes when you come back. Change this in the editor under **Tablet settings**. The same window explains how to add a brightness slider for the tablet.

## When something doesn't work

**The tablet's browser can't open the address.** Check that the tablet is on the same network and that you typed `http://`, not `https://`. Guest Wi-Fi usually can't reach the PC. If there are several addresses in the window, try the others.

**The tablet keeps looking for the PC.** Some routers block the search. Long-press that screen and type the PC's address without `http://` and without the port, for example `192.168.1.20`.

**Neither helps.** It's usually the firewall. In Windows, open **Allow an app through Windows Firewall**, find MyDeck and tick **Private**. Also check that Windows treats your network as private, not public, in the network's settings.

**The tablet says it isn't the computer you paired with.** This happens after you move to a new PC or delete MyDeck's data. Long-press the screen and pair again. If you did neither, don't continue: another computer on your network may be answering.

**CPU temperature is missing.** See [HWiNFO](#cpu-temperature-with-hwinfo).

Still stuck? Press **Feedback** in the app or [open an issue](https://github.com/harun-mutlu/MyDeck/issues/new/choose).

## Editing the deck

Click **Open editor** in the main window. Click an empty spot to add a tile, drag tiles to move them, drag a corner to resize them, and change the selected tile on the right. Changes save by themselves and reach the tablet right away. Undo and redo are at the top.

**Virtual deck** shows the same deck in a window on the PC, so you can try tiles without the tablet.

A tile can be:

- **A button** that opens an app, file or website, sends a key combination, types text or runs a list of steps. You can give it a second and third job for hold and double-tap.
- **An on/off tile** that shows whether something is on, such as your microphone or a recording
- **A slider** for the main volume, the microphone, one app or the tablet's brightness
- **A media tile** with cover art, playback buttons and a seek bar
- **A graph** for CPU, GPU, memory, disk or network
- **A clock, timer, stopwatch or weather tile.** Weather comes from [Open-Meteo](https://open-meteo.com/); set your city in **Settings**.
- **A plugin tile**, see [Plugins](#plugins)

### Pages

Add pages with the **+** on the left. A folder page opens from a tile. To have a page open when a program comes to the front, add the program under **Smart profile · open in these apps** in the page's settings.

### Looks

The palette icon at the top opens **Appearance and wallpaper**. Pick a theme and a tile style, use a picture or video as wallpaper, and save the look as a theme file to share. Press **OK** to send it to the tablet. Frosted glass needs a picture as wallpaper.

A single tile can look different from the rest. Click it and open **Text**, **Background**, **Frame and corners** or **Icon** on the right. **Copy look** and **Paste look** carry it to another tile, and one button uses it on the whole page. Anything you don't touch keeps following the theme.

## Connecting other apps

### OBS Studio

In OBS 28 or newer, open **Tools → WebSocket Server Settings**, turn the server on and copy the port and password into MyDeck's **Settings**. If OBS runs on the same PC, the address is `localhost`.

Tiles can switch scenes, start and stop recording or streaming, mute sources and show or hide them. Recording and streaming tiles follow OBS. The current state is also available in tile texts as variables like `{obs_scene}` and `{obs_recording}`.

### Home Assistant

In Home Assistant, open your profile, go to **Security** and create a long-lived access token. In MyDeck's **Settings**, enter the address you use for Home Assistant, such as `http://homeassistant.local:8123`, and the token. Tiles can then call any service, for example to switch a light or start a scene.

### Discord

In the editor, click **Discord** under the page, choose **Connect to Discord** and press the same button in the window that opens. Discord asks for your permission once. Then pick a tile from the list. Tiles can mute, deafen and join a voice channel (paste the channel's link into the tile), and they show what's really on.

This is still a trial, and Discord may not allow every account. If it doesn't, **Use shortcuts** can still mute and deafen with Discord's own keybinds, but the tiles won't show what's on.

OBS passwords, Home Assistant tokens and the Discord permission are stored encrypted for your Windows account.

### CPU temperature with HWiNFO

CPU temperature and power come from [HWiNFO](https://www.hwinfo.com/). While it's running, right-click **CPU Package** temperature and **CPU Package Power** in its sensor window and tick **Report value in Gadget**. On AMD, look for **CPU (Tctl/Tdie)** and **CPU PPT**. Turning on shared memory in HWiNFO works too.

GPU temperature and power work without it on NVIDIA cards. On other cards MyDeck shows GPU usage only.

## Plugins

A plugin is a folder with a `plugin.json` file and whatever scripts it needs, packed as a `.zip` or `.mydeckplugin` file. Open **Plugins** with the puzzle icon at the top of the editor and install the file there, or drop it on that window.

```json
{
  "id": "ping",
  "name": "Ping",
  "description": "Shows the round-trip time to an address.",
  "version": "1.0",
  "author": "you",
  "data": [
    {
      "id": "ping",
      "name": "Ping",
      "command": "powershell -NoProfile -ExecutionPolicy Bypass -File ping.ps1 \"{address}\"",
      "seconds": 5,
      "fields": [ { "id": "address", "name": "Address", "default": "1.1.1.1" } ]
    }
  ]
}
```

`actions` entries run their command when a tile is pressed. `data` entries run every `seconds` seconds and the last line they print becomes the tile's value. That line can also be JSON with keys such as `value`, `sub`, `color` and `percent` (0 to 1); [PLUGINS.md](../PLUGINS.md) lists the rest, including lists and graphs. `{field}` in a command is replaced with what the user set in that field: text, a pick from a list, a switch or a number. Passwords and API keys have a type of their own. They are kept encrypted and reach the script as environment variables, never on the command line.

A plugin tile that shows information can also hold up to four buttons of its own, and lists can have rows you tap. Both are under **Buttons** in the tile's settings.

When a plugin stops answering, its tile keeps the last information in faded colors and shows how old it is. Later it says what went wrong, and a tap tries again. **If information stops coming** sets how long that takes.

Plugins run commands on your PC with your permissions, so only install ones you trust. Examples are in [`samples/plugins`](../samples/plugins): Spotify, Discord, counter, ping, screen off, audio device switcher, power (sleep, restart, shut down), light/dark mode, system info and a PC overview that shows every ready-made layout. Each release also has them as ready-to-install `.mydeckplugin` files. To write your own, press **New plugin** in the Plugins window. MyDeck makes a small working plugin and opens a window where you see the tile while you change the script. [PLUGINS.md](../PLUGINS.md) walks you through it.

Plugins made for other deck apps don't work in MyDeck.

## Security

The first time a tablet connects, both screens show a code, and nothing works until you confirm it on both. After that the connection is encrypted, the tablet only talks to that PC, and the PC only accepts tablets you've confirmed. A tablet can only use the tiles on your deck; it can't send commands of its own.

The connection between the two never leaves your local network. MyDeck itself goes online for these:

- **Weather.** While you search for a city, the text you type, your Windows region (country) and the app's language go to [Open-Meteo](https://open-meteo.com/). After that, only the location of the city you picked. MyDeck never uses your actual location.
- **Updates.** It asks GitHub for the latest release.
- **Feedback**, only when you press send. It goes to a private Discord channel that the developer reads.
- **Discord**, only if you connect it.
- **ffmpeg**, a converter that is downloaded once if you use a video or GIF as wallpaper.
- **Plugins** can go online too, depending on what they do.

Android 5.1 and other old versions no longer get security updates and have known vulnerabilities. For an old tablet, it's a good idea to:

- **Use it only for MyDeck.** Don't browse the web or install other apps on it.
- **Put it on a guest network or a separate VLAN**, so it can't reach your other devices. It still has to reach the PC, so allow TCP 47801 (and TCP 47802 for the download page) between them. Many guest networks block all traffic to the main network, so check that yours lets you allow this. The automatic search (UDP 47800) usually doesn't cross networks, so type the PC's address on the tablet.

A USB mode, where the tablet doesn't have to join the network at all, is planned.

## Updates

MyDeck checks GitHub shortly after it starts and every six hours after that. If its windows are closed when a new version has been downloaded, it installs it by itself. Otherwise click **Restart and update** in the main window. You can turn off **Install updates automatically** in **Settings**; then it only checks when you press **Check now**.

When the PC has a newer tablet app inside, the tablet shows an update bar.

## Backups and removing MyDeck

Settings, your deck and its backups are in `%APPDATA%\MyDeck`. **Settings → Open data folder** takes you there. Once a day, when it starts or when you change the deck, MyDeck saves a copy of your deck and keeps the last 20. To go back, open **Backup and sharing** at the top of the editor and pick **Restore an earlier version…**. These copies hold the deck only, not your other settings.

To remove it from the PC, quit MyDeck and uninstall it from Windows Settings. The data folder stays, so a reinstall picks up where you left off; delete the folder if you don't want that. If you used the zip, turn off **Start with Windows** in **Settings**, quit MyDeck and then delete its folder.

To remove it from the tablet, uninstall it like any other app. If Android refuses, turn MyDeck off under **Device admin apps** in Android's security settings and try again.

## Building from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). The Android tools are downloaded into the `tools` folder by the setup script, so nothing else is installed system-wide.

```powershell
powershell -ExecutionPolicy Bypass -File scripts\setup.ps1    # JDK 17 and Android SDK into .\tools (asks you to accept the Android SDK licenses)
powershell -ExecutionPolicy Bypass -File scripts\build.ps1    # tablet APK and PC app into .\out
powershell -ExecutionPolicy Bypass -File scripts\release.ps1  # release files into .\dist
```

`build.ps1` closes a running MyDeck, including the installed one, and starts the new build. A build started from the source folder keeps its settings there, not in `%APPDATA%`. `release.ps1` makes the zip and the plugin files, and also `MyDeck-Setup.exe` if [Inno Setup 6](https://jrsoftware.org/isinfo.php) is installed.

A build made this way uses the Android debug key, so its APK can't update a tablet that has the official app. Official releases are built and signed by GitHub Actions (`.github/workflows/release.yml`) when a `v*` tag is pushed.

`scripts\install-apk.ps1` installs the APK over USB if you'd rather not use the browser.

Ports: UDP 47800 for discovery, TCP 47801 for the connection, TCP 47802 for the APK download page.
