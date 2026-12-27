# Contributing to MyDeck

Thanks for looking at the code. MyDeck is a small hobby project, so every report, plugin and fix makes a difference.

You don't have to write code to help. A clear bug report, a tested plugin or a better translation is just as welcome.

- **Found a bug or have an idea?** [Open an issue](https://github.com/harun-mutlu/MyDeck/issues/new/choose) and pick a form.
- **Want to write a plugin?** Read [PLUGINS.md](PLUGINS.md). You don't need to build MyDeck for that, and you can share the result with a form too.
- **Want to change MyDeck itself?** Read on. For anything bigger than a small fix, open an issue first, so you don't spend an evening on something that won't fit.
- **Found a security problem?** Please don't post it in public. Write it with **Feedback** in the main MyDeck window.

## Build it

You need Windows 10 or 11 and Git. There are two parts, and you can work on the PC app without building the tablet app.

### PC app only

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download), then:

```powershell
git clone https://github.com/harun-mutlu/MyDeck.git
cd MyDeck
dotnet run --project windows\MyDeck.Server
```

Close your installed MyDeck first (right-click the tray icon, **Quit**). Only one copy can run at a time.

This doesn't build the tablet app, so a tablet can't download it from this copy. You don't need one to try things: **Virtual deck** in the main window shows the deck on the PC, and its tiles work.

### PC and tablet app

This needs the .NET 10 SDK too.

```powershell
powershell -ExecutionPolicy Bypass -File scripts\setup.ps1
powershell -ExecutionPolicy Bypass -File scripts\build.ps1
```

`setup.ps1` puts JDK 17 and the Android SDK into the `tools` folder inside the repo and asks you to accept Google's licenses. It downloads several hundred MB. Nothing is installed system-wide. The first `build.ps1` downloads more for Gradle, so it takes a while.

`build.ps1` writes both apps to `out`. **It closes any running MyDeck, including your installed one**, and starts the new build.

### What a development build does

- It keeps its settings in the `config` folder of the repo and its plugins in `plugins`. Your real deck in `%APPDATA%\MyDeck` isn't touched.
- On its first start it sets itself to start with Windows. While **Start with Windows** is on, whichever copy you opened last is the one that starts, so open your installed MyDeck once when you're done. If you turned the setting off in the development build, turn it on again in your installed MyDeck.
- It updates itself when a newer release is out, which would overwrite your build. Turn off automatic updates in its Settings.
- To the tablet, it is a different computer. A tablet paired with your installed MyDeck will say "This isn't the computer you paired with". Long-press that screen to pair with the new one, and again when you go back.
- Its tablet app is signed with a debug key. Android won't install it over the official app, so remove that one first. A spare phone is handy here.

## How it works

The PC app does the work. The tablet draws tiles and reports touches.

1. The PC app reads the deck from `profile.json`.
2. The tablet finds the PC on the local network and connects over TLS. Both sides showed a code when they paired; after that the tablet only accepts that PC, and the PC only accepts tablets it knows.
3. The PC sends the layout as JSON, one message per line. Every message has a `t` with its type, such as `layout`, `state` or `sys`.
4. The tablet draws it. When you touch a tile, it sends the tile's `id` and what you did: pressed it, moved its slider, tapped pause. It never sends a command to run.
5. The PC looks the tile up in its own profile and runs the action.

Point 4 is a rule. The tablet may be old and unpatched, so it must not be able to make the PC do anything that isn't already on the deck.

## Where things are

### PC app: `windows/MyDeck.Server` (C#, WinForms)

| File | What it does |
| --- | --- |
| `Program.cs`, `MainForm.cs` | Start-up, main window, tray icon, pairing prompt |
| `Core/DeckServer.cs` | Talks to tablets: discovery, connection, layout, live values, tile presses |
| `Core/SecureLink.cs` | The PC's identity, pairing codes, list of paired tablets |
| `Core/Profile.cs` | What a deck is: pages, tiles, themes, actions |
| `Core/Actions.cs` | Runs an action |
| `Core/Plugins.cs` | Loads, installs and runs plugins |
| `Core/PluginRich.cs`, `PluginFields.cs`, `PluginMood.cs` | Plugin layouts, plugin settings, and waiting, old and failed tiles |
| `Core/Sensors.cs`, `Media.cs`, `Weather.cs`, `Audio.cs` | Where live values come from |
| `Core/Obs.cs`, `HomeAssistant.cs`, `Discord.cs` | OBS, Home Assistant and Discord |
| `Core/Assets.cs` | Prepares wallpapers, animated icons and videos for the tablet |
| `Core/ThemeFile.cs` | Opens and saves theme files |
| `Core/Updater.cs` | Finds and installs new releases |
| `Editor/EditorForm.cs` | The editor window |
| `Editor/EditorPanel.cs`, `LookPanel.cs` | The settings of the selected tile, on the right |
| `Editor/Jobs.cs` | The list of things a new tile can do |
| `Editor/DeckCanvas.cs` | Draws the deck on the PC, in the editor and the virtual deck |
| `Editor/CardPaint.cs`, `LivePreview.cs`, `WidgetPreview.cs`, `RichCard.cs` | Draw the tile background and each kind of tile |
| `Editor/ActionEditors.cs` | The settings of each action |
| `Editor/Modern.cs`, `Chrome.cs`, `Ui.cs` | Buttons, boxes, colors and window frames used everywhere |
| `Lang/Turkish.cs` | Turkish texts |

### Tablet app: `android/deck/src/main/java/app/mydeck` (Kotlin, no libraries)

| File | What it does |
| --- | --- |
| `MainActivity.kt` | The only screen, and the status and pairing messages |
| `Connection.kt` | Finds the PC, stays connected, handles messages |
| `SecureLink.kt` | Encryption, checking the PC's identity, file downloads |
| `Model.kt` | Turns the layout message into objects |
| `DeckView.kt` | Pages, touches, swipes, drawing the deck |
| `CardPainter.kt`, `CardLook.kt` | Tile backgrounds, styles and the look of a single tile |
| `LiveRenderer.kt`, `MediaRenderer.kt`, `WidgetRenderer.kt`, `RichCard.kt` | Draw each kind of tile |
| `CardButtons.kt` | Buttons and rows inside a tile |
| `LiveStore.kt`, `MediaStore.kt`, `WidgetStores.kt` | Keep the latest values |
| `ScreenManager.kt` | Turns the screen off and on with the PC |
| `WifiGuard.kt`, `WifiPolicy.kt` | Recover Wi-Fi on tablets that get stuck |
| `Turkish.kt` | Turkish texts |

### A typical change

To add a new setting to a tile, you usually touch these, in this order:

1. `Core/Profile.cs`: add the property. Make it optional, so old profiles still load.
2. `Core/DeckServer.cs`: put it in the layout message.
3. `Editor/EditorPanel.cs`, or `LookPanel.cs` for looks: let the user change it.
4. The drawing code on the PC, then `Model.kt` and the drawing code on the tablet.

**The same tile is drawn twice**, once in C# for the editor and once in Kotlin for the tablet. If you change how something looks, change both, or the editor will show something the tablet doesn't.

## Things to keep in mind

- **Old tablets matter.** The tablet app runs on Android 5.1 with little memory. Avoid work and new objects on every frame, and don't use newer Android features without a fallback.
- **PC and tablet versions can differ** for a while. The tablet should ignore messages and values it doesn't know.
- **No new libraries without asking.** Both apps have none on purpose.
- **Text on screen** is written in English inside `T("...")` on the PC and `I18n.t("...")` on the tablet. Add the Turkish version to `Turkish.cs` or `Turkish.kt` if you can. If you leave it out, English is shown and I'll add it.
- **Comments** in the code are mostly Turkish. Yours can be in English. Say why, not what.
- Match the style of the file you're in.

## Test it

There are no automated tests yet, so try your change by hand:

- The PC app builds without warnings: `dotnet build windows\MyDeck.Server`
- The virtual deck and the editor show the tile correctly, on a dark and on a light theme.
- If you touched the tablet app or the drawing code, try it on a real device. If you don't have one, say so in the pull request and I'll test it on mine.
- If you touched the profile, a deck made before your change still opens.

## Send it

1. Fork the repo and make a branch for your change.
2. Keep one pull request to one thing. Two fixes are easier to review as two pull requests.
3. Say what changes for the user and how you tried it. Add a screenshot if it can be seen.
4. Leave the version number alone. It goes up with each release.
5. Check that there are no passwords, keys, names or personal paths in your files. `config`, `plugins`, `out` and `tools` are ignored by Git; keep it that way.

I look at everything myself, in my free time, so an answer can take a few days. If I ask for changes or say no, it's about keeping the project small enough to look after, not about your work.

Your contribution is published under the project's [MIT license](LICENSE).
