# Writing a MyDeck plugin

Layouts, buttons inside tiles, setting types and the try window need MyDeck 1.2.0 or newer.

A plugin is a folder with a `plugin.json` file and the scripts it runs. It can add two things to MyDeck:

- **Data tiles**, which show something: a number, a name, a status.
- **Actions**, which do something when a button is pressed. People can put these on a tile of their own or as a button inside a data tile.

Your code runs on the PC, never on the tablet. MyDeck starts your command, reads what it prints and draws the tile. Any language works if you can start it from a command line. The examples use PowerShell because every Windows PC has it.

- [Your first plugin](#your-first-plugin)
- [plugin.json reference](#pluginjson-reference)
- [Fields](#fields)
- [Data tiles](#data-tiles)
- [A working plugin for every layout](#a-working-plugin-for-every-layout)
- [Actions](#actions)
- [Other languages](#other-languages)
- [When it doesn't work](#when-it-doesnt-work)
- [Saving data and passwords](#saving-data-and-passwords)
- [Packing and sharing](#packing-and-sharing)
- [Examples](#examples)

## Your first plugin

The quickest start is **Plugins → New plugin** in the MyDeck editor. Type a name, pick what the tile should look like and MyDeck makes a folder with a small working plugin. Then the [try window](#the-try-window) opens, where you see the tile while you change the script.

The rest of this chapter does the same by hand, so you see how the parts fit together. We'll build a tile that counts the days left until a date, then add a button that copies the result.

### 1. Show something

In the MyDeck editor, open **Plugins** (the puzzle icon in the top bar) and click the folder icon. That opens the folder MyDeck loads plugins from. Create a folder named `days-left` in it, with these two files.

`plugin.json`

```json
{
  "id": "days-left",
  "name": "Days left",
  "description": "Counts the days until a date.",
  "version": "1.0",
  "format": 1,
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
2. Click an empty spot on the page. A list of things a tile can do opens.
3. Choose **Plugins** on the left and pick **Days until**.

The tile now says "Hello from my plugin", on the PC and on the tablet.

### 3. Let the user choose a date

Something the user can set is called a field. Replace the `data` part of `plugin.json`:

```json
{
  "id": "days-left",
  "name": "Days left",
  "description": "Counts the days until a date.",
  "version": "1.0",
  "format": 1,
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
if (-not $ok) { '{"error":"Write the date like 2030-01-01"}'; exit 1 }

$left = ($day - (Get-Date).Date).Days
$tile = @{ value = "$left days"; sub = $Name }
if ($left -le 7) { $tile.color = '#FFB000' }
$tile | ConvertTo-Json -Compress
```

Instead of plain text, the script now prints one line of JSON. That's how you set the small second line and the color.

You changed `plugin.json`, so open **Plugins** again, click reload and close it. Click the tile and the two boxes show up in the panel on the right. If you only change the script, you don't need to reload; the next run uses the new file.

Type a wrong date on purpose. The tile shows your message, "Write the date like 2030-01-01". That's what the `error` line in the script is for.

### 4. Add a button

Add an `actions` list next to `data`:

```json
{
  "id": "days-left",
  "name": "Days left",
  "description": "Counts the days until a date.",
  "version": "1.0",
  "format": 1,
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

Reload, click an empty spot, choose **Plugins** and pick **Copy the days left**. Press the tile and paste somewhere.

That's a whole plugin. For one where the button and the tile share data, read [`samples/plugins/counter`](samples/plugins/counter).

## plugin.json reference

It has to be strict JSON: no comments and no comma after the last item.

**The plugin**

| Key | Needed | Meaning |
| --- | --- | --- |
| `id` | yes | Short name in lowercase letters, digits and dashes, up to 40 characters. |
| `name` | yes | Shown in the editor. |
| `description`, `version`, `author` | no | Shown in the Plugins window and before installing. Write the version as text: `"1.0"`. |
| `format` | recommended | Which version of these rules the file follows, as a number. The only one so far is `1`, and a file without it counts as `1`. It has nothing to do with `version`, which is your own. |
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
| `seconds` | no | Data only. How often to run, as a whole number. Default 10, minimum 2. |
| `pulse` | no | Data only. `true` makes an on / off tile glow on the tablet while it's on. |
| `fields` | no | Boxes the user fills in. |
| `icon` | no | Actions only. The button's picture, as `glyph:` and the code of a [Segoe Fluent icon](https://learn.microsoft.com/windows/apps/design/style/segoe-fluent-icons-font): `glyph:E777`. |
| `confirm` | no | Actions only. `true` turns on "Are you sure?" when someone puts this action on a data tile. Use it for things that can't be undone. People can turn it off. |
| `rowAction` | no | Data only. The `id` of the action that runs when a row is tapped, see [Buttons and rows](#buttons-and-rows). |

**Each entry in `fields`**

| Key | Needed | Meaning |
| --- | --- | --- |
| `id` | yes | `{id}` in the command is replaced with the value. |
| `name` | yes | Label above the box. |
| `type` | no | `text`, `list`, `switch`, `number` or `secret`. Without it, `text`. |
| `default` | no | Used until the user changes it. Without one, a list with `options` starts on the first, a switch is off and a number starts at `min` or 0. |
| `hint` | no | A short explanation. In a text box it's the gray text while the box is empty. |
| `required` | no | `true` means the command doesn't run while this is empty. |
| `options` | list | The choices, as text or as `{ "value": …, "name": … }`. |
| `optionsCommand` | list | A command that prints the choices. A list needs this or `options`; with both, `options` come first. |
| `other` | no | List only. `true` adds **Something else**, where people can type their own. |
| `min`, `max`, `step`, `unit` | no | Number only, written without quotes, except `unit`. |

[Fields](#fields) shows them in use.

Commands run through `cmd.exe` with the plugin folder as the working directory, and without a visible window.

## Fields

A field is something the user can set on the tile. Without a `type` it's a plain text box. There are four more types:

```json
"fields": [
  { "id": "server", "name": "Address", "required": true, "hint": "e.g. 192.168.1.20" },
  { "id": "show", "name": "What to show", "type": "list", "default": "cpu", "options": [ { "value": "cpu", "name": "Processor" }, { "value": "ram", "name": "Memory" } ] },
  { "id": "drive", "name": "Drive", "type": "list", "default": "C", "optionsCommand": "powershell -NoProfile -Command \"(Get-PSDrive -PSProvider FileSystem).Name\"" },
  { "id": "bar", "name": "Show the bar", "type": "switch", "default": "true" },
  { "id": "limit", "name": "Warn above", "type": "number", "default": "80", "min": 10, "max": 100, "step": 5, "unit": "%" },
  { "id": "key", "name": "API key", "type": "secret", "hint": "On the server under Settings, API keys" }
]
```

| `type` | What the user sees | What your command gets |
| --- | --- | --- |
| `text` | A text box | The text |
| `list` | Up to four short options side by side, or a drop-down list | The `value` of the picked option |
| `switch` | An on / off switch | `true` or `false` |
| `number` | A box with minus and plus buttons | The number with a dot, like `2.5`, always between `min` and `max` |
| `secret` | A hidden box with a **Save** button | Nothing in the command, see [Passwords and API keys](#passwords-and-api-keys) |

If a field is `required` and still empty, your command isn't run. The tile says "Address is empty" and starts working when it's filled in.

**Lists that depend on the PC.** `optionsCommand` runs when the user opens the tile's settings, in the plugin folder, for at most 15 seconds. Print one option per line. If the value and the name differ, print one line of JSON instead: `[{"value": "3", "name": "Living room"}]`. You can use other fields in it, like `{server}`, and the list is made again when they change. If the command fails, the user gets a text box and a **Try again** button.

**Text and list values in the command.** MyDeck changes them a little first:

- `"` becomes `'`
- `& | < > ^` and line breaks become spaces

Three things are left for you:

- **Always write `"{field}"` with quotes** in the command, or a value with a space splits in two.
- **`%NAME%` is expanded** by Windows. A field with `%USERNAME%` in it arrives as the user's name.
- **A backslash at the very end** cancels the closing quote. With `"{folder}"` and the value `C:\Games\`, the next argument becomes part of this one. If you ask for a folder, put `\.` after the field (`\"{folder}\\.\"` in `plugin.json`). `C:\Games\\.` still means the same folder.

If you need the text exactly as it was typed, read it from the environment instead. Every field is there as `MYDECK_FIELD_` and its `id` in capital letters, with `_` in place of anything that isn't a letter or a digit: `$env:MYDECK_FIELD_SERVER`.

Check the value in your script before you use it, especially in file paths and web addresses.

MyDeck 1.1.0 shows every field as a text box and doesn't know `required` or `MYDECK_FIELD_`. Write `default` in quotes, also for numbers and switches, or that version can't read your `plugin.json`.

### Passwords and API keys

Use a `secret` field. MyDeck encrypts what's typed there with Windows, for this user on this PC. It's kept apart from the profile, so it isn't in backups, and it can't be read back in the editor, only replaced or deleted. All tiles and actions of your plugin that have a secret with the same `id` share it.

Your script reads it from the environment:

```powershell
$headers = @{ 'X-Api-Key' = $env:MYDECK_FIELD_KEY }
try { $r = Invoke-RestMethod "http://$server/api/status" -Headers $headers -TimeoutSec 4 }
catch {
    if ("$_" -match '401') { '{"error":"The API key is wrong"}'; exit 1 }
    throw
}
```

- A secret is always needed. If your plugin also works without one, add `"required": false`.
- `{key}` in the command is refused, because other programs can see command lines.
- Don't print it, save it or put it in a web address. If it ends up in the error output anyway, MyDeck replaces it with dots before anyone sees it, unless it's shorter than 4 characters.
- It's cleared when the plugin is removed, and it has to be typed again on a new PC.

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
| `color` | `#RRGGBB`. Colors the border and the bar. |
| `percent` | A number from 0 to 1, drawn as a bar at the bottom. `"0.5"` in quotes is ignored. |
| `on` | `true` or `false`, without quotes. Lets an **On / off** tile follow your plugin, see below. |

All of them are optional, but the JSON must be on one line.

### Ready-made layouts

One value isn't always enough. Add `layout` and MyDeck draws a richer tile for you, on the PC and on the tablet, in the user's theme. You send text, numbers and pictures; you never have to think about sizes. When a tile is small, the least important parts go first.

| `layout` | What it shows | What it uses |
| --- | --- | --- |
| `summary` | State, rings, small values and a graph on one tile | `state`, `status`, `items`, `number`, `unit`, `numberName` |
| `values` | Several values, with bars or rings | `items` |
| `list` | Lines under each other | `items`, `empty` |
| `graph` | The last number and how it got there | `number`, `unit`, `state` |
| `image` | A picture | `image`, `note`, `empty` |
| `status` | Lights that say what's working | `items`, `empty` |

```json
{"layout": "values", "items": [{"name": "Movies", "percent": 0.72}, {"name": "Backups", "percent": 0.91, "state": "warn"}, {"name": "Free", "value": "1.8 TB"}]}
```

| Key | Meaning |
| --- | --- |
| `items` | Up to 24 entries. Each has a `name`, and if you like a short `value`, a `percent` from 0 to 1 and a `state`. In a list, plain text works too: `["Milk", "Bread"]`. Put the important ones first. |
| `state` | `good`, `warn`, `bad` or `wait`. Colors the entry, or the whole tile when it's outside `items`. Leave it out if there's nothing to say. |
| `status` | A few words next to the title of a `summary`, like `Disk filling up`. |
| `number` | The number right now, without quotes. **MyDeck keeps the readings of the last half hour and draws the graph**, so don't save them yourself. Send `null` if you couldn't read it, and the graph shows a gap. |
| `unit`, `numberName` | `ms`, and what the number is called on a `summary`. |
| `image` | Path to a `.png`, `.jpg` or `.bmp` file, relative to the plugin folder or full. Web addresses don't work, download the file first. MyDeck makes it smaller for the tablet and only sends it again when the file changes. |
| `note` | Small text in the corner of the picture, like the time it was taken. |
| `empty` | What to say when there are no `items` or there's no picture. |

If the name of an entry changes over time (`C: 87 GB free`), also give it an `id` that never does (`C:`). The limits and names people set on the tile then stay with it.

People can change a lot of this in the tile's settings, and you don't have to do anything for it:

- how it's drawn: bars, rings or a list for `values`, the whole picture or a filled tile for `image`
- which entries show, in what order and under what name
- when an entry with a `percent`, or the `number` of a `graph`, turns yellow or red. Their limits replace your `state`.
- the graph: filled, line or bars, how many minutes it covers, an average line

So send everything you know and pick sensible defaults. Entries people hide are still sent.

In PowerShell, write `ConvertTo-Json -Compress -Depth 4`, and put `@( )` around `items` or a single entry won't arrive as a list.

MyDeck 1.1.0 doesn't know layouts and shows only `value` and `sub`. If your plugin should make sense there too, send them along with the layout.

### Buttons and rows

People can put up to four buttons inside a data tile, with your actions or MyDeck's own jobs. You don't send anything for this. Write the actions, give them short names and an `icon`, and they show up under **Buttons** in the tile's settings. If an action has a field with the same `id` as a field of the data tile, it gets the value set on the tile, and nobody has to type the server address twice. Give both fields the same `default`.

A `list` or `status` tile can also do something for each row: tick off a task, restart one service. Name the action in `rowAction`:

```json
{
  "data": [
    { "id": "services", "name": "Services", "command": "powershell -NoProfile -ExecutionPolicy Bypass -File services.ps1", "seconds": 30, "rowAction": "restart" }
  ],
  "actions": [
    { "id": "restart", "name": "Restart", "icon": "glyph:E777", "command": "powershell -NoProfile -ExecutionPolicy Bypass -File restart.ps1" }
  ]
}
```

Rows can be tapped only after the person turns it on in the tile's settings. A `list` gets a circle to tick, a `status` tile gets a button on every row and asks "Are you sure?" first.

Your script finds out which row it was from the `MYDECK_ROW` environment variable. It holds the row's `id`, or its `name` if you didn't send an `id`:

```powershell
$row = $env:MYDECK_ROW
if ($row -notin 'immich', 'jellyfin') { [Console]::Error.WriteLine('Unknown service'); exit 1 }
```

`{row}` in the command works too, but there `"`, `%`, `&` and the like are replaced, so names can change on the way. Check the row before you use it, above all if the names come from the internet. MyDeck only runs the action for a row that's on the tile at that moment.

An action used in `rowAction` isn't offered as a normal button, because it wouldn't know which row to work on.

### How often it runs

The command only runs while a tile uses it. Two tiles with the same field values share one run. A run is stopped if it takes longer than `seconds` (or 5 seconds, whichever is longer).

Starting PowerShell takes time and some CPU on every run. Use the longest interval that still feels right: 2 to 5 seconds for something you watch, 60 or more for something like disk space.

### When there's no information

MyDeck draws these for you, on every layout. You don't need to print anything special:

- **Waiting.** Until the first answer arrives, the tile shows a pale outline of the layout it had last time.
- **Old.** One failed run doesn't show. After two in a row, and once the last answer is over a minute old, the tile keeps showing it with faded colors and its age, like "3 min ago".
- **Failed.** After 10 minutes the tile says what went wrong, and a tap on it tries again. If there was never an answer, it says so right away. People can change the 10 minutes under **If information stops coming** in the tile's settings.

A failed run is repeated after 30 seconds at the latest, even if `seconds` is much longer. If it keeps failing, it's repeated every `seconds`, at most 5 minutes apart.

If you know what's wrong, say it in your own words. Print this as the last line:

```json
{"error": "The password is wrong"}
```

The tile shows that text, up to 70 characters. It counts as a failed run with any exit code.

Without it MyDeck picks a short text: "Couldn't reach the server", "No answer in time", "Couldn't understand the plugin's answer" or "Couldn't get the information". If a field without a `default` was left empty, it says which one. What your command wrote to the error output never goes on the tile, because it's often long and technical. People can read and copy it in the tile's settings.

```powershell
try { $r = Invoke-RestMethod "http://$server/status" -TimeoutSec 4 }
catch {
    if ("$_" -match '401') { '{"error":"The password is wrong"}'; exit 1 }
    throw
}
```

### On / off tiles

If something can be on or off, print `on` and people can use an on / off tile with its own icon, texts and colors for each state. The easiest way is to give the data tile and the action that switches it the same `id`: the editor then offers them as one ready-made tile. Otherwise people pick **My own on / off tile** under **Advanced**, choose your data tile under **How does it know it's on?**, and set the jobs for turning on and off.

```powershell
@{ value = 'Recording'; on = $true } | ConvertTo-Json -Compress
```

The tile changes when your script reports the new state, not when it's pressed, so it never shows something that isn't true. MyDeck runs the script again right after a press. Add `"pulse": true` to the data tile in `plugin.json` to make the tile glow on the tablet while it's on.

## A working plugin for every layout

Each of these is complete. Make a folder with the name shown, copy the two files into it and reload the Plugins window. **New plugin** in that window writes the same scripts for you.

### `summary`

The state of the PC: two rings, the uptime and a CPU graph.

`my-pc/plugin.json`

```json
{
  "id": "my-pc",
  "name": "My PC",
  "version": "1.0",
  "format": 1,
  "data": [
    {
      "id": "main",
      "name": "My PC",
      "command": "powershell -NoProfile -ExecutionPolicy Bypass -File my-pc.ps1",
      "seconds": 5
    }
  ]
}
```

`my-pc/my-pc.ps1`

```powershell
# Everything on one tile: state, rings, small values and a graph.
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'

$os = Get-CimInstance Win32_OperatingSystem
$cpu = (Get-CimInstance Win32_Processor | Measure-Object LoadPercentage -Average).Average
$memory = 1 - $os.FreePhysicalMemory / $os.TotalVisibleMemorySize
$up = (Get-Date) - $os.LastBootUpTime

$tile = @{
    layout = 'summary'
    # state colors the whole tile, status is the text next to the title.
    state = 'good'
    status = 'All good'
    # Entries with a percent become rings, the others small values.
    items = @(
        @{ name = 'CPU'; percent = $cpu / 100 }
        @{ name = 'Memory'; percent = $memory }
        @{ name = 'Uptime'; value = '{0}d {1}h' -f $up.Days, $up.Hours }
    )
    # This number becomes the graph.
    numberName = 'CPU'
    number = $cpu
    unit = '%'
}
if ($memory -gt 0.9) { $tile.state = 'warn'; $tile.status = 'Memory almost full' }
$tile | ConvertTo-Json -Compress -Depth 4
```

### `values`

How full every drive is. A drive turns yellow at 85 percent and red at 95.

`drives/plugin.json`

```json
{
  "id": "drives",
  "name": "Drives",
  "version": "1.0",
  "format": 1,
  "data": [
    {
      "id": "main",
      "name": "Drives",
      "command": "powershell -NoProfile -ExecutionPolicy Bypass -File drives.ps1",
      "seconds": 60
    }
  ]
}
```

`drives/drives.ps1`

```powershell
# Several values with bars: how full every drive is.
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'

$items = foreach ($d in Get-CimInstance Win32_LogicalDisk -Filter 'DriveType = 3' | Where-Object Size) {
    $full = 1 - $d.FreeSpace / $d.Size
    # state colors the entry: good, warn, bad or wait. $null means there's nothing to say.
    $state = if ($full -gt 0.95) { 'bad' } elseif ($full -gt 0.85) { 'warn' } else { $null }
    @{ name = $d.DeviceID; percent = $full; state = $state }
}
# @( ) keeps a single entry a list.
@{ layout = 'values'; items = @($items) } | ConvertTo-Json -Compress -Depth 4
```

### `list`

The newest files in a folder. The user picks the folder and how many files to show.

`newest-files/plugin.json`

```json
{
  "id": "newest-files",
  "name": "Newest files",
  "version": "1.0",
  "format": 1,
  "data": [
    {
      "id": "main",
      "name": "Newest files",
      "command": "powershell -NoProfile -ExecutionPolicy Bypass -File newest-files.ps1 -Folder \"{folder}\\.\" -Count \"{count}\"",
      "seconds": 15,
      "fields": [
        { "id": "folder", "name": "Folder", "type": "text", "default": "%USERPROFILE%\\Downloads" },
        { "id": "count", "name": "How many files?", "type": "number", "default": "6", "min": 1, "max": 20 }
      ]
    }
  ]
}
```

`newest-files/newest-files.ps1`

```powershell
# Lines under each other: the newest files in a folder.
param([string]$Folder, [int]$Count = 6)
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $Folder)) { throw "There's no folder $Folder" }
$items = Get-ChildItem -LiteralPath $Folder -File | Sort-Object LastWriteTime -Descending | Select-Object -First $Count | ForEach-Object {
    # The first text is the line itself, value is the short text on the right.
    @{ name = $_.Name; value = $_.LastWriteTime.ToString('HH:mm') }
}
# empty is what the tile says when there's nothing to list.
@{ layout = 'list'; items = @($items); empty = 'No files' } | ConvertTo-Json -Compress -Depth 4
```

### `graph`

How fast an address answers. The script sends one number and MyDeck draws the rest.

`answer-time/plugin.json`

```json
{
  "id": "answer-time",
  "name": "Answer time",
  "version": "1.0",
  "format": 1,
  "data": [
    {
      "id": "main",
      "name": "Answer time",
      "command": "powershell -NoProfile -ExecutionPolicy Bypass -File answer-time.ps1 -Address \"{address}\"",
      "seconds": 5,
      "fields": [
        { "id": "address", "name": "Address", "type": "text", "default": "1.1.1.1", "hint": "e.g. 1.1.1.1 or google.com" }
      ]
    }
  ]
}
```

`answer-time/answer-time.ps1`

```powershell
# A number and its graph: how fast an address answers.
param([string]$Address = '1.1.1.1')
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'

$ms = $null
try {
    $reply = (New-Object System.Net.NetworkInformation.Ping).Send($Address, 1500)
    if ($reply.Status -eq 'Success') { $ms = [int]$reply.RoundtripTime }
} catch { }

# Send only the number of this moment. MyDeck remembers the old ones and draws the graph.
# $null leaves a gap in it.
$state = if ($null -eq $ms) { 'bad' } elseif ($ms -gt 100) { 'warn' } else { $null }
@{ layout = 'graph'; number = $ms; unit = 'ms'; state = $state } | ConvertTo-Json -Compress
```

### `image`

The newest picture in a folder, for example your last screenshot.

`last-picture/plugin.json`

```json
{
  "id": "last-picture",
  "name": "Last picture",
  "version": "1.0",
  "format": 1,
  "data": [
    {
      "id": "main",
      "name": "Last picture",
      "command": "powershell -NoProfile -ExecutionPolicy Bypass -File last-picture.ps1 -Folder \"{folder}\\.\"",
      "seconds": 15,
      "fields": [
        { "id": "folder", "name": "Folder", "type": "text", "default": "%USERPROFILE%\\Pictures\\Screenshots" }
      ]
    }
  ]
}
```

`last-picture/last-picture.ps1`

```powershell
# A picture: the newest one in a folder.
param([string]$Folder)
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'

$picture = Get-ChildItem -LiteralPath $Folder -File -ErrorAction SilentlyContinue |
    Where-Object { $_.Extension -in '.png', '.jpg', '.jpeg', '.bmp' } | Sort-Object LastWriteTime -Descending | Select-Object -First 1

# image is a file path, not a web address. note is the small text in the corner.
if ($picture) { $tile = @{ layout = 'image'; image = $picture.FullName; note = $picture.LastWriteTime.ToString('HH:mm') } }
else { $tile = @{ layout = 'image'; empty = 'No pictures' } }
$tile | ConvertTo-Json -Compress
```

### `status`

Which programs are running.

`programs/plugin.json`

```json
{
  "id": "programs",
  "name": "Programs",
  "version": "1.0",
  "format": 1,
  "data": [
    {
      "id": "main",
      "name": "Programs",
      "command": "powershell -NoProfile -ExecutionPolicy Bypass -File programs.ps1 -Programs \"{programs}\"",
      "seconds": 10,
      "fields": [
        { "id": "programs", "name": "Programs, with commas between them", "type": "text", "default": "explorer, notepad" }
      ]
    }
  ]
}
```

`programs/programs.ps1`

```powershell
# Lights: which of these programs are running.
param([string]$Programs = 'explorer')
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'

$items = foreach ($name in $Programs -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ }) {
    $on = [bool](Get-Process -Name $name -ErrorAction SilentlyContinue)
    # good is a green light, bad is red, wait is gray.
    @{ name = $name; value = $(if ($on) { 'Running' } else { 'Closed' }); state = $(if ($on) { 'good' } else { 'wait' }) }
}
@{ layout = 'status'; items = @($items); empty = 'No programs' } | ConvertTo-Json -Compress -Depth 4
```

## Actions

An action worked if its command ends with exit code 0. Its output is ignored. If it fails, the tablet shows "couldn't run" with the tile's name, and the full error goes to the MyDeck log.

A command is stopped after 30 seconds, along with the programs it started.

When an action runs from a button or a row inside a data tile, that button shows how it went, and the first line you write to the error output is shown on the tablet. Make it something a person understands: `[Console]::Error.WriteLine("The server did not answer")`. MyDeck also runs that data tile again right away.

Only that tile is updated right away. Other tiles show the change the next time they run.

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

### The try window

Open **Plugins** and press the play button next to your plugin. You don't need a tile on a page for this.

- On the left are the plugin's fields. Change them and the tile is read again.
- On the right is the tile, in the size you pick, and under it everything your command printed, with the error output and how long it took.
- It runs again each time you save a script or `plugin.json`, so keep it next to your text editor.
- It knows the usual mistakes and says how to fix them: JSON spread over several lines, `percent` as 42 instead of 0.42, a missing comma in `plugin.json` with its line number, broken letters.
- An action does the real thing, so it only runs when you press **Run it**.
- **Add to the page** puts the tile on your deck with the settings you tried.

### By hand

You can also run the command yourself. Open a terminal in the plugin folder and paste the command from `plugin.json`, with real values in place of the fields and `"` in place of `\"`. Most problems show up right there.

| What you see | Usual reason |
| --- | --- |
| The plugin isn't in the list | `plugin.json` can't be read. The MyDeck log says where. Look for a comma after the last item or a missing quote. |
| "Every action and data tile needs an id and a command" | One entry is missing `id` or `command`. |
| "This plugin was made for a newer MyDeck" | `format` is higher than this MyDeck knows. Update MyDeck. If it's your own file, write `1`. |
| In the log: "The JSON value could not be converted to System.Int32" | `seconds` isn't a whole number. Write `5`, not `"5"` or `2.5`. |
| "Waiting for information" doesn't go away | The first run hasn't finished. |
| "Couldn't get the information" | The command failed. Open **If information stops coming** in the tile's settings to read its error output. If it only says "error (1)", the command didn't say why. Use `throw 'message'` in PowerShell to see it there, or print an `error` line to show it on the tile. |
| "Couldn't reach the server" | The same, but the error output looks like a connection problem. |
| "No answer in time" | It's too slow. Raise `seconds` or do less work. |
| "Couldn't understand the plugin's answer" | It isn't valid JSON, or the file in `image` is missing, damaged or over 20 MB. The try window says which. For JSON, use `ConvertTo-Json -Compress`. |
| `}` is on the tile | The JSON is spread over several lines. Use `ConvertTo-Json -Compress`. |
| No bar | `percent` is text. Send a number. |
| "This tile needs a newer MyDeck" | MyDeck doesn't know that `layout`. Check the spelling. |
| In the try window: "The picture wasn't found" | The path in `image` is wrong. It's relative to the plugin folder. |
| A graph with one dot | It's just starting. A point is added on every run. |
| "Address is empty" | That field is `required` or a `secret`, and nobody has filled it in yet. |
| "The setting … a secret can't be put in the command" | Take `{key}` out of `command` and read `$env:MYDECK_FIELD_KEY` in the script. |
| `Ã¼` or `?` instead of `ü` | See the first two points under this table. |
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

For passwords and API keys use a `secret` field, see [Passwords and API keys](#passwords-and-api-keys). Everything else that's typed into a field is kept as plain text in the user's MyDeck profile and backups.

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
- `ping`: a data tile with a bar, colors and a field
- `system-info`: three data tiles from one script, with a drive picker filled by a command
- `pc-overview`: a tile for every ready-made layout
- `audio-device`: a list of devices made by the plugin itself, and a Windows API called from PowerShell
- `power`: several actions with a number field
- `theme`: reads and writes the registry
- `spotify`: a tile with the current song and artist, and actions that control one program
- `discord`: mute and deafen with Discord's own keybinds, and jump to a channel by its link
