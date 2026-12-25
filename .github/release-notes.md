**Your tablet needs one minute of attention with this update.** The connection between the tablet and the PC is now encrypted, and the old tablet app can't use it. After the PC app updates itself:

1. The tablet shows an update bar. Tap it and install the new app.
2. Both screens show a code. If it's the same, confirm it on the PC and on the tablet.

Your deck and settings stay as they are.

Updating from 1.0.1 or older, Windows may show a MyDeck error window ("Unhandled exception") for a few seconds. That's the old version failing to close. You don't need to do anything: the new version closes it and starts by itself.

## New

- **Encrypted connection.** Everything between the tablet and the PC is encrypted. The tablet only connects to the PC you paired it with, and the PC only lets in tablets you accepted.
- **Three more themes:** Pure black, Paper and High contrast.
- **Tile styles:** Classic, Flat, Outline, Glossy, Shadow and Frosted glass. They work with every theme.
- **Theme files.** Save your look, with or without the wallpaper, and share it.
- **OBS Studio.** Switch scenes, start and stop recording or streaming, mute, show or hide sources. Tiles follow what OBS is doing.
- **Home Assistant.** Turn lights and plugs on or off, activate scenes or call any service.
- **Type text.** A tile can type a text for you, with the date, time or your own variables in it.
- **YouTube Music slider.** Controls the volume of the [YouTube Music desktop app](https://github.com/th-ch/youtube-music) itself. Its API Server plugin has to be on.
- **On / off tiles can follow a plugin.** The tile changes its icon, text and color with what the plugin reports.
- **Spotify plugin.** Play, pause and skip in Spotify only, open a playlist from a tile and see the current song. No account or Premium needed.
- **Discord plugin.** Mute, deafen and jump to a channel. Mute and deafen use a keybind you set in Discord. Some games block those keys; an On / off tile for the Windows microphone works there.
- **Five more sample plugins:** counter, audio device switcher, power, light/dark mode and system info.

## Better

- **Picking a weather city is easier.** Cities and districts show up as you type, in Settings or on the weather tile itself. If the weather can't be read, MyDeck now tries again after a minute.
- **Updates finish by themselves.** The old version could show an error while closing and stay open, so the new one couldn't start.
- Some older tablets lose Wi-Fi and never get it back. On Android 9 and older, MyDeck now notices this and turns Wi-Fi off and on again.

## For plugin authors and contributors

- [How to write a plugin](https://github.com/harun-mutlu/MyDeck/blob/main/PLUGINS.md), from the first file to fixing common problems
- [How to build and change MyDeck](https://github.com/harun-mutlu/MyDeck/blob/main/CONTRIBUTING.md)
- If your plugin compares text in PowerShell, use `-cmatch`; `-match` trips over the letter I on a Turkish Windows.
- [Forms](https://github.com/harun-mutlu/MyDeck/issues/new/choose) for bugs, ideas and plugins

Thanks to @houguang, whose request for more themes and better plugins shaped this release.

## Install

1. Download `MyDeck-Setup.exe` below and run it. No admin rights needed. Prefer a portable copy? Take `MyDeck-win-x64.zip`, unzip it anywhere and run `MyDeck.exe`.
2. The app isn't code-signed, so Windows may say "Windows protected your PC". Click **More info**, then **Run anyway**.
3. On the tablet, open the address shown in the MyDeck window and install the app.
4. Open MyDeck on the tablet. If both screens show the same code, confirm it on the PC and on the tablet.

Needs 64-bit Windows 10 (version 2004 or newer) or Windows 11 and Android 5.1 or newer. Nothing else to install.

`MyDeck-win-x64.zip.sha256` holds the SHA-256 checksum of the zip.
