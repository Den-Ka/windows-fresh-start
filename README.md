# Windows Fresh Start

**Set up a freshly installed Windows the way you like it — in a few clicks, and again next time with one click.**

You just reinstalled Windows. Now comes the boring part: hiding ads in the Start menu, turning on file extensions, moving the taskbar to the left, removing apps you never use, installing your browser, Discord, Steam and the rest. Next time you reinstall, you do it all again from memory.

Windows Fresh Start does this for you. It shows everything on a few simple pages, you tick what you want, press **Apply**, and it does the work. It then remembers your choices, so after your next Windows install you just run it again — everything is already picked.

![Prepare the system](Docs/screenshots/prepare.png)

## What it can do

The app has seven pages:

| Page | What you can set |
| --- | --- |
| **Prepare the system** | Restore point, display layout and refresh rate, Windows language, keyboard layout, time zone, PC name, screen and sleep timers, sign-in without a PIN, activation check |
| **Look and habits** | File Explorer, file extensions, hidden files, Downloads folder location, dark or light theme, taskbar, widgets, lock screen picture, Print Screen key, Sticky Keys |
| **Start menu** | All apps list, recommendations, ads, web results in search, pins, folders next to the power button |
| **Install programs** | Browser, archiver, graphics driver, Discord, Telegram, Steam, VLC, OBS and more — downloaded from official sources. Some get set up too: for example, qBittorrent gets your download folder |
| **Remove clutter** | Preinstalled apps you probably don't need: Copilot, Xbox apps, News, Weather, Teams, OneDrive, Edge and others |
| **Privacy** | Advertising ID, diagnostics, tailored ads, search history, cloud search, lock screen notifications |
| **Startup and background** | What starts with Windows, Edge background work, automatic Recycle Bin cleanup |

![Look and habits](Docs/screenshots/look.png)

### It starts from how your Windows is set up now

Every switch and list first shows the **current** state of your Windows. Nothing changes until you tick a step and press **Apply**.

- The **tick on the left** decides whether a step is changed at all. Without it, Windows stays as it is.
- The **switch or list on the right** decides what the step becomes. Moving the switch ticks the step for you.

The label on the right of each step tells you what is going on:

- **Set** / **Installed** / **Done** — already the way you want it.
- **Will change** / **Will be installed** — happens when you press Apply.
- **Set up by hand** — Windows does not let apps change this. The summary at the end gives you an **Open** button that takes you straight to the right place. If Windows does not even tell whether it is done (Notepad tabs), press **Already done** and the step stops reminding you. The mark is kept in `Profile\done-by-hand.json` and counts only for this Windows installation.

![Start menu, dark theme](Docs/screenshots/start-menu-dark.png)

### Honest about what Windows allows

Some things Windows only lets *you* change (for example, the default browser). The app tells you what is left and opens the right window for you.

### Pins in Start

Every program on the **Install programs** page has a **Pin** tick. Windows cannot add a single pin, but it can export the whole list and take a whole list back through the `ConfigureStartPins` policy (Windows 11 24H2 with KB5062660, build 26100.4770, and newer). The app reads your list, adds the ticked programs, hands it back and removes the policy a few seconds later, so you can still change the pins yourself. The previous list is saved in `Profile\Start pins`. If Start has folders that Windows does not export, the app leaves the pins alone.

### If Windows does not let Edge go

The Edge uninstaller looks at who started it: it lets Windows Settings through and may turn the app down. Then the app opens *Installed apps* in Settings, you press **Uninstall** there, and the app goes on by itself once Edge is gone. If you press **Hide** instead (or Settings has no working button), its shortcuts and its line in *Installed apps* go away, the files stay. To show it again, copy `Profile\Edge\Microsoft Edge.lnk` to `C:\ProgramData\Microsoft\Windows\Start Menu\Programs` and delete the value `SystemComponent` in `HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Microsoft Edge`.

![Summary](Docs/screenshots/summary.png)

### Older Windows

A step that needs a newer Windows says **Update needed**, is left out of **Apply**, and its tooltip names the version. The versions are in `"Requires"` in `Steps\actions.json`.

### Updates

On start the app asks GitHub for a newer release and offers to install it. It downloads the archive, compares its SHA-256 with the one GitHub reports, replaces the files in the same folder and opens again. Your `Profile` and `Lock Backgrounds` stay, and programs you added to the `Steps` files are carried over. The replaced files are kept in `Profile\Previous version`. Betas are offered only if you already run a beta. Nothing about you or your PC is sent.

### English and Russian

The app starts in Russian if your Windows is in Russian, and in English otherwise. You can switch the language at any time in the list at the top left.

## How to use it

1. Download **Windows-Fresh-Start.zip** from the [Releases](../../releases) page.
2. Extract the whole archive to any folder. It does not run from inside the archive.
3. Run **Windows Fresh Start.exe** and allow it to run as administrator.
   Windows may show a blue *“Windows protected your PC”* window, because the app is not signed with a paid certificate. Press **More info** → **Run anyway**.
4. Go through the pages on the left, tick what you want, and press **Apply**.
5. Tip: tick **Create a restore point** on the first page before your first run.

Want to just look around? Start it with `--preview`: everything works the same, but Windows is not changed.

## Keep your setup for next time

Press **Save choices** (or agree when the app asks on closing). Your ticks and options are saved to `Profile\force-profile.json` **inside the app folder** — the app writes nothing to AppData or anywhere else.

So the whole idea is simple:

1. Set everything up once and save.
2. Keep the folder — on a USB stick, in the cloud, on another drive.
3. After your next Windows install, run it again and press **Apply**.

## Your own lock screen pictures

Put your pictures (`.jpg`, `.png`, `.bmp`) into the **Lock Backgrounds** folder next to the app. They appear on the **Look and habits** page under **Lock screen picture**. You can pick one, or let the app choose a random one. The file name becomes the caption under the picture.

![Install programs](Docs/screenshots/install.png)

## Add your own programs to install

Programs are installed with **WinGet**, the package manager built into Windows. You can add any program it knows without changing code — just edit two text files in the `Steps` folder:

1. Find the program's ID. In a command prompt run:
   ```
   winget search obsidian
   ```
2. In `Steps\windows.steps.json`, copy the block of any program (for example `"I05"`, VLC) and change:
   - `Id` — a new unique ID, for example `"I40"`
   - `Title` and `Description` — what you will see in the app
   - `Group` — the heading it goes under, `Order` — its place in the list
   - `Icon` — the logo file name (without `.png`)
3. In `Steps\actions.json`, in the `"Installers"` section, add a line with the same ID:
   ```json
   "I40": { "Name": "^Obsidian", "Url": "https://obsidian.md", "Package": "Obsidian.Obsidian" },
   ```
   `Name` is how the program is called in Windows *Installed apps*, `Package` is the WinGet ID.
   Optional: `"StartName": "^Telegram$"` — how it is called in Start, if that differs. Programs from this section are never offered for unpinning; usually the app recognises them by their folder, and `StartName` helps when it cannot.
   Optional, in `windows.steps.json`: `"Pin": true` ticks **Pin** for this program from the start, `"Pin": false` removes the tick (for programs without a Start menu shortcut).
4. Optional: put a square PNG logo into `Assets\Apps`, and add an English title and description to `Steps\windows.steps.en.json`.

### Add a choice to a list (browser, archiver)

Some steps let you pick one program from a list, like the browser or the archiver. To add your own option, for example PeaZip to the archivers:

1. In `Steps\windows.steps.json`, find the step (`"I04"` for the archiver) and add the name to `Choices`: `["7-Zip", "NanaZip", "WinRAR", "PeaZip"]`. Optionally add its logo to `ChoiceIcons`.
2. In `Steps\actions.json`, under `"Installers"` → `"I04"` → `"Options"`, add the same name:
   ```json
   "PeaZip": { "Name": "^PeaZip", "Url": "https://peazip.github.io", "Package": "Giorgiotani.Peazip" }
   ```

Any install step can get such a list: give it `Choices` in `windows.steps.json` and an `Options` block in `actions.json`.

If the app shows **Catalog errors** on the first page after your edit, check the commas and quotes in the JSON.

## If something goes wrong

- Every run writes a log to `Profile\Logs` in the app folder.
- If the app crashes, it saves a `crash-….log` file there too — that is the file to share when asking for help.
- Before big changes, use the restore point step: Windows can roll everything back.

## Requirements

- Windows 10 or Windows 11
- .NET Framework 4 (already part of Windows)
- Administrator rights
- Internet connection for installing programs

## For developers

The app is a single WPF window in C# 5, compiled with the `csc.exe` that ships with Windows — no Visual Studio or SDK needed:

```powershell
powershell -ExecutionPolicy Bypass -File Source\build.ps1
```

`Source\test-handler.ps1` tests the handler on made-up Windows states; it works in a registry key of its own and changes nothing else.

This builds a ready-to-run folder `Build` with `Windows Fresh Start.exe` and copies the catalog from `App` next to it (pass `-Output <folder>` to build elsewhere). Your `Profile` and `Lock Backgrounds` there are never overwritten. The catalog of steps lives in `App\Steps`:

- `windows.steps.json` — the steps, their pages, groups and options
- `windows.steps.en.json` — English texts for the steps
- `actions.json` — data for the handler: registry values, installers, apps to remove
- `windows.ps1` — the handler that checks and applies every step

For a release, set the version in `Source\AppVersion.cs`, tag it `v<version>` and attach the folder as `Windows-Fresh-Start.zip`: the app finds updates by this name.

Useful switches: `--validate` checks the catalog and reports missing translations, `--preview` opens the app without changing Windows, `--lang en|ru` picks the language for one run.

---

Program names and logos belong to their owners. Windows Fresh Start is not affiliated with Microsoft.
