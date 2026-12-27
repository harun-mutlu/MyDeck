<div align="center">

<img src="docs/logo.svg" width="72" alt="MyDeck logo">

# MyDeck

**Turn an old Android tablet or phone into a control panel for your Windows PC.**

<a href="https://github.com/harun-mutlu/MyDeck/releases/latest/download/MyDeck-Setup.exe"><img src="https://img.shields.io/badge/Download_for_Windows-ff6b5e?style=for-the-badge" height="40" alt="Download for Windows"></a>
<a href="docs/GUIDE.md"><img src="https://img.shields.io/badge/Read_the_guide-2f5a63?style=for-the-badge" height="40" alt="Read the guide"></a>

<img src="docs/hero.webp" alt="A tablet next to a PC monitor. A tap on the tablet switches the desk lamp on, a slider changes the PC volume, and another tap locks the PC.">

[![Release](https://img.shields.io/github/v/release/harun-mutlu/MyDeck?color=ff6b5e&label=release)](https://github.com/harun-mutlu/MyDeck/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/harun-mutlu/MyDeck/total?color=2f5a63)](https://github.com/harun-mutlu/MyDeck/releases)
[![License](https://img.shields.io/github/license/harun-mutlu/MyDeck?color=5b6478)](LICENSE)

</div>

Got an old tablet in a drawer? Give it a job. Open apps, press shortcuts, run macros, turn down one noisy app, check how hot the CPU is, skip a song or switch the desk lamp off without leaving your game.

It's free, with no account, no paid tier and no limit on the number of tiles. The tablet talks straight to your PC over your own network. The app is in English and Turkish.

[Get started](#get-started) | [Guide](docs/GUIDE.md) | [Write a plugin](PLUGINS.md) | [Releases](https://github.com/harun-mutlu/MyDeck/releases) | [Report a problem](https://github.com/harun-mutlu/MyDeck/issues/new/choose)

## Get started

1. Run [`MyDeck-Setup.exe`](https://github.com/harun-mutlu/MyDeck/releases/latest/download/MyDeck-Setup.exe) on the PC. It installs for your user only.
2. In the tablet's browser, open the address shown in the MyDeck window and download the app. It isn't on Google Play, so Android asks you to allow installs from the browser.
3. Open MyDeck on the tablet, check that both screens show the same code, and confirm on both.

That's it. A sample deck appears on the tablet, ready to change.

Windows may warn you about the installer because it isn't code-signed. The source is all here, and GitHub builds each release from it. The [step-by-step guide](docs/GUIDE.md#install) shows what to click, and has [fixes](docs/GUIDE.md#when-something-doesnt-work) for when the tablet can't find the PC.

| On the PC | On the tablet or phone |
| --- | --- |
| Windows 11, or 64-bit Windows 10 (2004 or newer) | Android 5.1 or newer |

Both need to be on the same network. The screen stays on while you use the PC and can turn itself off when the PC is idle or shut down.

## Build your deck on the PC

Click an empty spot, pick what the tile should do and drag it where you want it. Changes save by themselves and show up on the tablet right away. Every tile can have its own colors, icon, frame and text.

![The MyDeck editor on Windows, with a tile being recolored](docs/editor.webp)

## Control OBS from the tablet

Switch scenes, start recording, mute the mic and turn down only the game. If you go live or start recording from the PC, the tiles on the tablet change too.

![A tablet next to a microphone, with tiles for OBS scenes, recording, going live, camera, light, music and game volume](docs/stream.webp)

## What a tile can do

- **Apps and shortcuts:** open apps, files and websites, press key combinations, type text or run several steps in a row. A tile can do something else when you hold or double-tap it.
- **Sound:** sliders for the PC, the microphone or a single app
- **Music and video:** cover art, play, pause, skip and a seek bar for whatever is playing
- **PC stats:** CPU, GPU, memory, disk and network graphs
- **Discord:** mute, deafen and switch voice channels (new and still a trial)
- **Smart home:** lights, plugs and scenes through Home Assistant
- **Every day:** clock and date, timers, a stopwatch and weather
- **Pages:** folders, and pages that open by themselves when you start a program

## Change how it looks

Pick one of the nine built-in themes or your own colors, put a picture or video behind the tiles, or use frosted glass over a picture. You can save the look as a file and share it.

![The same deck on three tablets: glass tiles over a wallpaper, bright gradient buttons, and a light paper theme](docs/themes.webp)

## Add what's missing with a plugin

A plugin is a small folder with a script in it. It can show a list, a status board, a graph or a picture, and put buttons on the same tile. **New plugin** in the app makes a working one and shows the tile while you edit it. It can be written in any language you can start from a command line.

![A tablet with example plugin tiles: server status, a to-do list, a photo and a ping graph](docs/plugins.webp)

The plugins in the picture are examples. Spotify, audio device switching, sleep and shut down, dark mode and a few more are [ready to install](https://github.com/harun-mutlu/MyDeck/releases/latest). [PLUGINS.md](PLUGINS.md) covers the rest.

## Privacy and security

The connection between the tablet and the PC stays on your local network and is encrypted. A new tablet can't do anything until you confirm the same code on both screens. After that it can only use the tiles you put on your deck.

MyDeck goes online for weather, updates, feedback you choose to send, Discord if you connect it, and one download the first time you use a video or GIF as wallpaper. There's no tracking. [The guide](docs/GUIDE.md#security) has the details, plus advice for tablets that no longer get Android updates.

## Not there yet

- The PC side runs on Windows only, and there's no iPhone or iPad app.
- The tablet connects over the network. USB is planned.
- Plugins made for other deck apps don't work here.

## Help out

If you find MyDeck useful, a star helps other people find it. Ideas and bug reports are welcome too: press **Feedback** in the app or [open an issue](https://github.com/harun-mutlu/MyDeck/issues/new/choose). To work on the code, start with [CONTRIBUTING.md](CONTRIBUTING.md) and [building from source](docs/GUIDE.md#building-from-source).

MyDeck is released under the [MIT license](LICENSE). The desk scenes are 3D renders with MyDeck's own screens in them. The song, artist and cover are made up.
