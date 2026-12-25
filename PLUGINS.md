# Writing a MyDeck plugin

A plugin is a folder with a `plugin.json` file and the scripts it runs. It can add two things to MyDeck:

- **Data tiles**, which show something: a number, a name, a status.
- **Actions**, which do something when a button is pressed.

Your code runs on the PC, never on the tablet. MyDeck starts your command, reads what it prints and draws the tile. Any language works if you can start it from a command line. The examples use PowerShell because every Windows PC has it.

- [Your first plugin](#your-first-plugin)
- [plugin.json reference](#pluginjson-reference)
- [Fields](#fields)
- [Data tiles](#data-tiles)
- [Actions](#actions)
- [Other languages](#other-languages)
- [When it doesn't work](#when-it-doesnt-work)
- [Saving data and passwords](#saving-data-and-passwords)
- [Packing and sharing](#packing-and-sharing)
- [Examples](#examples)

## Your first plugin

We'll build a tile that counts the days left until a date, then add a button that copies the result.

### 1. Show something

In the MyDeck editor, open **Plugins** (the puzzle icon in the top bar) and click the folder icon. That opens the folder MyDeck loads plugins from. Create a folder named `days-left` in it, with these two files.

`plugin.json`

```json
{
  "id": "days-left",
  "name": "Days left",
  "description": "Counts the days until a date.",
  "version": "1.0",
  "author": "you",
  "data": [
    {
      "id": "days",
      "name": "Days until",
      "command": "powershell -NoProfile -ExecutionPolicy Bypass -File days-left.ps1",
      "seconds": 60
    }
  ]
}
```

`days-left.ps1`

```powershell
'Hello from my plugin'
```

### 2. Put it on the deck

1. Click the reload icon in the Plugins window. **Days left** appears in the list. Close the window.
2. Double-click an empty cell in the editor to add a tile.
3. Change its type to **Plugin data tile** and pick **Days left · Days until**.

The tile now says "Hello from my plugin", on the PC and on the tablet.

### 3. Let the user choose a date

Text the user can type is called a field. Replace the `data` part of `plugin.json`:

```json
{
  "id": "days-left",
  "name": "Days left",
  "description": "Counts the days until a date.",
  "version": "1.0",
  "author": "you",
  "data": [
    {
      "id": "days",
      "name": "Days until",
      "command": "powershell -NoProfile -ExecutionPolicy Bypass -File days-left.ps1 -Name \"{name}\" -Date \"{date}\"",
      "seconds": 60,
      "fields": [
        { "id": "name", "name": "What for", "default": "New Year" },
        { "id": "date", "name": "Date", "default": "2030-01-01", "hint": "Year-month-day, e.g. 2030-01-01" }
      ]
    }
  ]
}
```

And the script:

```powershell
param([string]$Name, [string]$Date)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$day = [datetime]::MinValue
$ok = [datetime]::TryParseExact($Date, 'yyyy-MM-dd', [cultureinfo]::InvariantCulture, 'None', [ref]$day)
if (-not $ok) { throw 'Write the date like 2030-01-01' }

$left = ($day - (Get-Date).Date).Days
$tile = @{ value = "$left days"; sub = $Name }
if ($left -le 7) { $tile.color = '#FFB000' }
$tile | ConvertTo-Json -Compress
```

Instead of plain text, the script now prints one line of JSON. That's how you set the small second line and the colour.

You changed `plugin.json`, so open **Plugins** again, click reload and close it. The two boxes show up in the tile's settings. If you only change the script, you don't need to reload; the next run uses the new file.

Type a wrong date on purpose. The tile shows a dash and your message, "Write the date like 2030-01-01".

### 4. Add a button

Add an `actions` list next to `data`:

```json
{
  "id": "days-left",
  "name": "Days left",
  "description": "Counts the days until a date.",
  "version": "1.0",
  "author": "you",
  "data": [
    {
      "id": "days",
      "name": "Days until",
      "command": "powershell -NoProfile -ExecutionPolicy Bypass -File days-left.ps1 -Name \"{name}\" -Date \"{date}\"",
      "seconds": 60,
      "fields": [
        { "id": "name", "name": "What for", "default": "New Year" },
        { "id": "date", "name": "Date", "default": "2030-01-01", "hint": "Year-month-day, e.g. 2030-01-01" }
      ]
    }
  ],
  "actions": [
    {
      "id": "copy",
      "name": "Copy the days left",
      "description": "Puts the text on the clipboard, ready to paste.",
      "command": "powershell -NoProfile -ExecutionPolicy Bypass -File copy.ps1 -Name \"{name}\" -Date \"{date}\"",
      "fields": [
        { "id": "name", "name": "What for", "default": "New Year" },
        { "id": "date", "name": "Date", "default": "2030-01-01", "hint": "Year-month-day, e.g. 2030-01-01" }
      ]
    }
  ]
}
```

`copy.ps1`

```powershell
param([string]$Name, [string]$Date)
$ErrorActionPreference = 'Stop'

$left = ([datetime]::ParseExact($Date, 'yyyy-MM-dd', [cultureinfo]::InvariantCulture) - (Get-Date).Date).Days
Set-Clipboard "$left days until $Name"
```

Reload, add a normal button tile, set its action to **Plugin** and pick **Days left · Copy the days left**. Press the tile and paste somewhere.

That's a whole plugin. For one where the button and the tile share data, read [`samples/plugins/counter`](samples/plugins/counter).

## plugin.json reference

It has to be strict JSON: no comments and no comma after the last item.

**The plugin**

| Key | Needed | Meaning |
| --- | --- | --- |
| `id` | yes | Short name in lowercase letters, digits and dashes, up to 40 characters. |
| `name` | yes | Shown in the editor. |
| `description`, `version`, `author` | no | Shown in the Plugins window and before installing. Write the version as text: `"1.0"`. |
| `data` | one of the two | List of data tiles. |
| `actions` | one of the two | List of actions. |

Tiles remember a plugin by its **folder name**. When MyDeck installs a package, the folder is named after `id`. When you make the folder yourself, give it the same name as `id`. Don't change `id` in a later version, or everyone's tiles lose the plugin.

**Each entry in `data` and `actions`**

| Key | Needed | Meaning |
| --- | --- | --- |
| `id` | yes | Unique in its list. Tiles remember this too, so don't change it later. |
| `name` | recommended | Shown in the editor. |
| `description` | no | A sentence about the entry. |
| `command` | yes | The command line to run. |
| `seconds` | no | Data only. How often to run, as a number. Default 10, minimum 2. |
| `fields` | no | Boxes the user fills in. |

**Each entry in `fields`**

| Key | Needed | Meaning |
| --- | --- | --- |
| `id` | yes | `{id}` in the command is replaced with the value. |
| `name` | yes | Label above the box. |
| `default` | no | Used until the user types something. |
| `hint` | no | Grey text in the empty box. |

Commands run through `cmd.exe` with the plugin folder as the working directory, and without a visible window.

## Fields

Every field is a plain text box, and the value reaches you as text. MyDeck changes it a little first:

- `"` becomes `'`
- `& | < > ^` and line breaks become spaces

Three things are left for you:

- **Always write `"{field}"` with quotes** in the command, or a value with a space splits in two.
- **`%NAME%` is expanded** by Windows. A field with `%USERNAME%` in it arrives as the user's name.
- **A backslash at the very end** swallows the closing quote. With `"{folder}"` and the value `C:\Games\`, the next argument gets glued on. If you ask for a folder, put `\.` after the field (`\"{folder}\\.\"` in `plugin.json`). `C:\Games\\.` still means the same folder.

Check the value in your script before you use it, especially in file paths and web addresses.

## Data tiles

MyDeck reads the **last line** your command prints that isn't empty. Plain text works and is cut at 60 characters:

```
42 ms
```

A line of JSON gives more control:

```json
{"value": "42 ms", "sub": "1.1.1.1", "color": "#4ADE80", "percent": 0.21}
```

| Key | Meaning |
| --- | --- |
| `value` | The big text. It shrinks to fit, so keep it short. |
| `sub` | Small line under it. |
| `color` | `#RRGGBB`. Colours the border and the bar. |
| `percent` | A number from 0 to 1, drawn as a bar at the bottom. `"0.5"` in quotes is ignored. |
| `on` | `true` or `false`, without quotes. Lets an **On / off** tile follow your plugin, see below. |

All of them are optional, but the JSON must be on one line.

The command only runs while a tile uses it. Two tiles with the same field values share one run. A run is stopped if it takes longer than `seconds` (or 5 seconds, whichever is longer).

Starting PowerShell takes time and some CPU on every run. Use the longest interval that still feels right: 2 to 5 seconds for something you watch, 60 or more for something like disk space.

### On / off tiles

If something can be on or off, print `on` and people can use a normal **On / off** tile with its own icon, texts and colours for each state. In the editor they pick **Plugin** under **Where the state comes from**, choose your data tile, and set the action that switches it.

```powershell
@{ value = 'Recording'; on = $true } | ConvertTo-Json -Compress
```

The tile changes when your script reports the new state, not when it's pressed, so it never shows something that isn't true. MyDeck runs the script again right after a press. Add `"pulse": true` to the data tile in `plugin.json` to make the tile glow on the tablet while it's on.

## Actions

An action worked if its command ends with exit code 0. Its output is ignored. If it fails, the tablet shows "couldn't run" with the tile's name, and the full error goes to the MyDeck log.

A command is stopped after 30 seconds, along with the programs it started.

An action and a data tile don't talk to each other. If a button changes something a tile shows, the tile catches up at its next run.

## Other languages

| Language | Command | Note |
| --- | --- | --- |
| Batch file | `.\\my-plugin.cmd \"{name}\"` | Keep the `.\\` at the start. |
| Program | `.\\my-plugin.exe \"{name}\"` | Put the `.exe` in the plugin folder. |
| Python | `python my-plugin.py \"{name}\"` | The user needs Python. Say so in the description. |

These are written as they appear in `plugin.json`, where `\` is `\\` and `"` is `\"`.

MyDeck reads output as UTF-8. In Python, start with:

```python
import sys
sys.stdout.reconfigure(encoding="utf-8")
```

## When it doesn't work

First run it by hand. Open a terminal in the plugin folder and paste the command from `plugin.json`, with real values in place of the fields and `"` in place of `\"`. Most problems show up right there.

| What you see | Usual reason |
| --- | --- |
| The plugin isn't in the list | `plugin.json` can't be read. The MyDeck log says where. Look for a comma after the last item or a missing quote. |
| "Every action and data tile needs an id and a command" | One entry is missing `id` or `command`. |
| "The JSON value could not be converted to System.Int32" | `seconds` is in quotes. Write `5`, not `"5"`. |
| The tile stays on `…` | The first run hasn't finished, or the plugin is turned off in the Plugins window. |
| A dash and a message | The command failed. The message is the first line of its error output. |
| A dash and "error (1)" | The command failed without saying why. In PowerShell use `throw 'message'`. |
| "The command didn't finish in time" | It's too slow. Raise `seconds` or do less work. |
| `}` or the JSON itself is on the tile | It isn't valid JSON, or it's spread over several lines. Use `ConvertTo-Json -Compress`. |
| No bar | `percent` is text. Send a number. |
| `Ã¼` or `?` instead of `ü` | See the next two points. |
| My change to `plugin.json` has no effect | Reload in the Plugins window, then close it. |
| "couldn't run" on the tablet | Read the MyDeck log. |

The log is in the main MyDeck window, and in `logs\server.log` in the data folder (**Settings → Open data folder**).

For PowerShell scripts:

- Save `.ps1` files as **UTF-8 with BOM** if they contain anything but English letters. Windows PowerShell reads other files with an old encoding.
- Put `[Console]::OutputEncoding = [System.Text.Encoding]::UTF8` at the top if you print such text.
- Put `$ErrorActionPreference = 'Stop'` at the top. Without it, many errors are skipped and the command still counts as successful.
- Don't name a variable `$input`. PowerShell already uses it.
- Numbers inside text follow the user's language, so `"$x"` and `'{0:N1}' -f $x` can differ between PCs. Let `ConvertTo-Json` write `percent`.

## Saving data and passwords

Don't save files in the plugin folder. Installing a new version replaces the whole folder. Use a folder of your own under `%APPDATA%`, as the `counter` sample does.

There's no safe place for passwords or API keys yet. Whatever is typed into a field is kept as plain text in the user's MyDeck profile and backups. Don't ask for a secret in a field. If your plugin needs one, tell the user to set it as a Windows environment variable and read it from there. MyDeck has to be restarted to see a new variable. That isn't encrypted either, but it stays out of backups they may share.

## Packing and sharing

1. Zip the contents of the folder, so that `plugin.json` is at the top of the zip. A zip with one folder inside also works.
2. Rename `days-left.zip` to `days-left.mydeckplugin`.
3. Try it: open **Plugins → Install plugin** and choose the file, or drop it on that window.

Before you share it, check that:

- it works with the default field values, or tells the user what to fill in
- wrong values give a message a person can understand
- there are no names, paths or keys of your own in the files
- the description says what it needs: Python, a certain program, an internet connection
- you raised `version` if this is an update

To show it to others, [open an issue](https://github.com/harun-mutlu/MyDeck/issues/new/choose) and pick **Share or request a plugin**. Attach the `.zip`; GitHub doesn't accept the `.mydeckplugin` ending.

Plugins run with the user's Windows permissions and MyDeck doesn't sandbox them. People will want to read your script before they install it, so keep it readable and don't pack an `.exe` without its source.

## Examples

In [`samples/plugins`](samples/plugins):

- `counter`: a tile and buttons that share saved data. Start here.
- `screen-off`: the smallest possible action
- `ping`: a data tile with a bar, colours and a field
- `system-info`: three data tiles from one script
- `audio-device`: calls a Windows API from PowerShell
- `power`: several actions with a number field
- `theme`: reads and writes the registry
