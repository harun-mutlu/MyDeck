# MyDeck

MyDeck turns an Android tablet into a control panel for your Windows PC. You put tiles on a grid and each tile does something on the computer: open an app, press a shortcut, run a macro, change the volume of one app, show CPU temperature, control whatever is playing.

The tablet and the PC talk over your local network, and the connection is encrypted. Nothing between them goes through the internet.

![The MyDeck editor with the sample deck](docs/editor.png)

## What you need

- A 64-bit Windows 10 (version 2004 or newer) or Windows 11 PC
- An Android tablet or phone running Android 5.1 or newer
- Both on the same Wi-Fi or local network

## Install

1. Download `MyDeck-Setup.exe` from the [latest release](https://github.com/harun-mutlu/MyDeck/releases/latest) and run it. It installs for your user only and doesn't need admin rights. If you'd rather not install anything, download `MyDeck-win-x64.zip` instead, unzip it anywhere and run `MyDeck.exe`.
2. The app isn't code-signed, so Windows may show "Windows protected your PC" the first time. Click **More info** and then **Run anyway**. Windows Firewall will then ask about network access; allow it on private networks.
3. On the tablet, open the browser and go to the address shown in the MyDeck window. Download and install the APK. Android may ask you to allow installs from the browser.
4. Open MyDeck on the tablet. It finds the PC by itself. The first time, both screens show a code; if it's the same, confirm it on the PC and on the tablet.

If the tablet can't find the PC (some routers block broadcast traffic), long-press the status screen on the tablet and type the PC's address by hand.

## Security

The first time a tablet connects, both screens show a code, and nothing works until you confirm it on both. After that the connection is encrypted, the tablet only talks to that PC, and the PC only accepts tablets you've confirmed. A tablet can only press tiles that are on your deck; it can't send commands of its own.

The connection itself never leaves your local network. MyDeck uses the internet for weather, update checks, feedback you send, and a one-time download of a converter (ffmpeg) if you use a video or GIF. For weather, the city you type and the location of the city you pick go to [Open-Meteo](https://open-meteo.com/); MyDeck never looks up where you are. Plugins can use the internet too.

Android 5.1 and other old Android versions no longer get security updates and have known vulnerabilities. If you're using an old tablet, it's a good idea to:

- **Put the tablet on a guest network or a separate VLAN**, so it can't reach your other devices. MyDeck still has to reach the PC, so allow TCP 47801 (and TCP 47802 for the APK download page) between the tablet and the PC. Many routers' guest networks block all traffic to the main network, so check that yours lets you allow this. Discovery (UDP 47800) usually doesn't cross networks, so you'll need to type the PC's address on the tablet by hand.
- **Use the tablet only for MyDeck.** Don't browse the web or install other apps on it.

An optional USB mode, where the tablet doesn't have to join the network at all, is planned.

## Editing the deck

Click **Open editor** in the main window. Click an empty spot to add a tile, drag tiles around, change them on the right, and changes reach the tablet as soon as you save. The **Virtual deck** window shows the same deck on the PC, and you can use every tile there too.

![The virtual deck window](docs/virtual-deck.png)

Tile types:

- Buttons that open apps, files or websites, send key combinations, type text, or run a list of steps
- Sliders for the main volume, the microphone, or a single app
- Media tiles with cover art, play/pause and a seek bar
- Sensor graphs: CPU, GPU, RAM, disk, network. Temperatures and power need [HWiNFO](https://www.hwinfo.com/) running with shared memory turned on.
- Clocks, timers, stopwatches, calendar and weather (weather data from [Open-Meteo](https://open-meteo.com/))
- Folders and pages
- OBS Studio: switch scenes, start and stop recording or streaming, mute sources, show or hide sources. On/off tiles follow OBS, and its state is available as variables like `{obs_scene}` and `{obs_recording}`.
- Home Assistant: call any service, such as turning a light or plug on and off, or activating a scene

OBS and Home Assistant are set up under **Settings**. For OBS, turn on **Tools → WebSocket Server Settings** in OBS 28 or newer and copy the port and password. For Home Assistant, create a long-lived access token from your profile page. Passwords and tokens are stored encrypted for your Windows account.

Pages can switch on their own when a given program comes to the front.

Under **Appearance and wallpaper** you can pick a theme and a tile style, use an image or a video as wallpaper, and save your look as a theme file to share.

A single tile can look different from the rest. Click it and open **Text**, **Background**, **Frame and corners** or **Icon** on the right. **Copy look** and **Paste look** carry it to another tile, and one button uses it on the whole page. Anything you don't touch keeps following the theme.

## Plugins

This page describes the code on `main`. The try window, ready-made layouts, buttons inside tiles, tile styles and the new setting types come with the next release and aren't in 1.1.0. [Here is everything that's coming](.github/release-notes.md).

A plugin is a folder with a `plugin.json` file and whatever scripts it needs, packed as a `.zip` or `.mydeckplugin` file. Install it from **Plugins** in the editor, or drop the file on that window.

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

`actions` entries run their command when a tile is pressed. `data` entries run every `seconds` seconds and the last line they print becomes the tile's value. If that line is JSON, these keys are read: `value`, `sub`, `color` and `percent` (0 to 1). `{field}` in a command is replaced with what the user set in that field: text, a pick from a list, a switch or a number. Passwords and API keys have a type of their own and are kept encrypted.

A tile that shows information can also hold up to four buttons of its own, and lists can have rows you tap. Both are under **Buttons** in the tile's settings.

When a plugin stops answering, its tile keeps the last information in faded colours and shows how old it is. Later it says what went wrong, and a tap tries again. **If information stops coming** sets how long that takes.

Plugins run commands on your PC with your permissions, so only install ones you trust. Examples are in [`samples/plugins`](samples/plugins): Spotify, Discord, counter, ping, screen off, audio device switcher, power (sleep, restart, shut down), light/dark mode, system info and a PC overview that shows every ready-made layout. Each release also has them as ready-to-install `.mydeckplugin` files. To write your own, press **New plugin** in the Plugins window. MyDeck makes a small working plugin and opens a window where you see the tile while you change the script. [PLUGINS.md](PLUGINS.md) explains the rest.

Plugins made for other deck apps don't work in MyDeck.

## Updates

The PC app checks GitHub for a new release when it starts and every six hours after that. A new version is downloaded and installed by itself while MyDeck sits in the tray, or you can click the update button in the main window. You can turn automatic updates off in Settings. When the PC app has a newer tablet app inside, the tablet shows an update bar.

## Where things are stored

Settings, the profile and backups are in `%APPDATA%\MyDeck`. **Settings → Open data folder** takes you there. Uninstalling MyDeck from Windows Settings leaves this folder alone, so a reinstall picks up where you left off.

## Building from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). The Android tools are downloaded into the `tools` folder by the setup script, so nothing else is installed system-wide.

```powershell
.\scripts\setup.ps1      # JDK 17 and Android SDK into .\tools (asks you to accept the Android SDK licenses)
.\scripts\build.ps1      # tablet APK and PC app into .\out
.\scripts\release.ps1    # MyDeck-win-x64.zip and its .sha256 into .\dist
```

A build made this way uses the Android debug key, so its APK can't update a tablet that has the official app. Official releases are built and signed by GitHub Actions (`.github/workflows/release.yml`) when a `v*` tag is pushed.

`scripts\install-apk.ps1` installs the APK over USB if you'd rather not use the browser.

Ports: UDP 47800 for discovery, TCP 47801 for the connection, TCP 47802 for the APK download page.

## Feedback and contributing

Use **Feedback** in the main window or the editor, or [open an issue](https://github.com/harun-mutlu/MyDeck/issues/new/choose).

Want to help or change something yourself? See [CONTRIBUTING.md](CONTRIBUTING.md).

## License

MIT
