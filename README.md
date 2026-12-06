# FusionDesk

One program instead of three: TranslucentTB, Rainmeter and Atoll. The Windows taskbar is hidden by default, and its functions (launching apps, open windows, settings) work from the Dynamic Island at the top of the screen.

## Dynamic Island (the top island)

* **Collapsed** — the time. If system load is shown (in the "Always" mode, or in a game), the CPU and RAM readings appear next to it. While music is playing, the cover art, an equalizer and the time are shown. When the track changes, the title and artist appear for a few seconds.
* **Hover over it** — the island expands: cover art, title and artist, progress, the ⏮ ⏯ ⏭ buttons, the clock with the date, and the "Show system load" switch. The › arrow under the switch opens a panel with the "In games" or "Always" mode and a choice of readings (Time, CPU, RAM, Network, Battery). By default, Time, CPU and RAM are on, in the "In games" mode. Below is the transparency slider: drag it with the mouse; the bar is coloured like the island (for black, the accent colour is used). If "Show system load" is off, the collapsed island shows only the time or the cover art.
* **Date** (top right of the expanded island) — a click opens a calendar under the island. The ‹ › arrows move between months; a click on the month name returns to the current month. Today is highlighted in the accent colour. The calendar closes when you click the date again, click elsewhere on the island, or move the cursor off the island.
* **Click the island** — the Start menu: search, pinned apps, Wi-Fi, Bluetooth, volume, folders and power (details below). The menu closes about 1.5 s after the cursor leaves it, provided nothing was typed in the last 3 s. It also closes after an app is launched. **⚙** — the settings window, **✕** — close.
* **Right-click the island** — does nothing on the background. On an app tile it pins or unpins the app, as before. The settings open with the **⚙** button.
* **Scroll the wheel over the island** — the volume changes by 5 % a notch, and a notice shows it. The wheel does nothing in the start menu and the timer.
* **Win key** — one press opens the same menu, another press closes it. On by default; see the "Win key" section below.
* **Click the time** — the collapsed island, or the large clock in the expanded island, opens the timer and stopwatch (see below).
* **Drop a file on the island** — drag a file onto the island and it opens in the program associated with it (see "Dragging files" below).

## Timer and stopwatch

* Open them by clicking the time: the clock in the collapsed island, or the large clock at the top right of the expanded island.
* The **Stopwatch / Timer** switch is in the top row of the panel. Stopwatch: "Start" and "Pause", "Lap" (records the lap time; the last three are kept), and "Reset".
* Timer: the 1, 5, 10 and 25 min buttons start the countdown at once. "Pause" stops it, "Reset" returns the chosen time. When the time is up, the island shows "Time is up" and plays the system sound.
* The panel closes with its ✕ button or about 1.5 s after the cursor leaves it. The stopwatch and timer keep running. The end of a countdown is visible even when the panel is closed: the island shows a notification.

## Dragging files

* Drag a file onto the island: while the file is over it, the island shows its name and type. A dropped file opens in the program that Windows associates with it. A folder opens in File Explorer.
* Up to five files at a time.
* Programs, scripts and shortcuts (`.exe`, `.com`, `.bat`, `.cmd`, `.ps1`, `.msi`, `.vbs`, `.js`, `.jar`, `.lnk`, `.reg` and similar) are not started by dragging: the island says so. That way, an installer dragged by accident will not run.
* If a file has no associated program, the island reports it. The log (`DROP`) records the drop and the number of files.

## Start menu in the island

* **Search** — the menu takes the keyboard, so you can type right after it opens. Search opens with the English keyboard layout, so Latin letters are typed as they are, even when Windows uses Russian. A language label (EN or RU) sits at the right of the search box: clicking it switches the layout, and the label shows the current one. Ctrl+A selects the whole query: the next letter replaces it, and Backspace and Delete erase the selection. Search looks through apps, Windows Settings pages and files (via the Windows Search index), and also offers a web search (Bing). ↑ ↓ choose a row, Enter opens it. Files are searched after a pause in typing, so the "Searching files…" line stays for a second or two.
* **Quick switches** — Wi-Fi and Bluetooth (a click turns the adapter on or off), and volume: a slider and a mute button.
* **Pinned** — your apps, up to 16 (two rows of 8). A click launches an app, a right-click unpins it. If more than 16 are pinned, the extra ones are kept in the file but are not shown in the menu.
* **All apps** — the list as in the Windows Start menu, in pages of 24. Right-click an app to pin it (pin icon) or unpin it.
* **Running** — up to 8 open windows. A click switches to the window; a right-click pins it.
* **Chevron ^** — at the right of the bottom row, to the right of the palette button. It opens a small panel above it with the programs that have a tray icon (the ones Windows hides behind the arrow on the taskbar) and the other programs that have a window. A click opens the program's window, including a window hidden in the tray. A right-click opens actions: "Open window", "Close window" (only for programs with a window; works like the window's close button), "Pin to the island" or "Unpin from the island", and "Open program folder". Dimmed rows have no window and cannot be opened from here. The mouse wheel scrolls a long list, "‹ Back" returns to the list, and a click outside the panel closes it. The list is refreshed when the panel opens and every 3 seconds while it is open.
* **Palette** — the button to the left of the chevron; opens the Appearance page (see below).
* **Bottom row** — File Explorer, Documents, Downloads, Settings. The ⏻ button opens: Sleep, Lock, Sign out, Restart, Shut down. Sign out, restart and shut down need a second press ("Confirm") within 4 seconds.
* **Motion** — buttons light up when pressed and fade out smoothly; the chevron panel and the Appearance page open with a smooth transition.

By default, on first launch, eight apps are pinned: the ones you use most often (based on the Windows launch history, UserAssist, and open windows). The list is stored in `%APPDATA%\FusionDesk\pinned.txt`, one line per app: `Name<Tab>path`. You can edit the file by hand. If you delete it, the list is filled with the defaults again on the next launch.

Icons are read in the background: at first a letter on a coloured background is shown, then the app's icon.

## Appearance

The Appearance page opens with the palette button in the bottom row of the menu. There you can choose:

* **Mode** — "Normal" or "In games". Colour, style, transparency and photo are set separately for each mode; the island in a full-screen game uses the "In games" mode. If no photo is set for "In games", the normal photo is used.
* **Colour** — the colour dots (black by default) and the round button to the right of the pink one. Pressing the button opens a colour wheel: it grows out of the button and darkens the page. Drag around the wheel or click on it to choose a hue and saturation; the brightness is kept, and if the colour is darker than 20 %, the wheel brightens it. The wheel closes when you press the button again, click outside it, or press Esc; the chosen colour stays. The **Brightness** slider to the right of the "Colour" row changes the brightness from 4 % to 100 % and does not change the hue (for black, it gives shades of grey). Transparency applies to the chosen colour: green stays green, just semi-transparent.
* **Style** — Glass, Matte, Droplet, Flat, Neon. "Flat" almost completely covers the photo, so the first photo you choose switches the style to "Glass" (if it was "Flat").
* **Transparency** — a slider from 0 to 85 %. The default is 1 % for "Normal" and 16 % for "In games". You can also drag the slider in the expanded island; it applies to the current mode.
* **Background photo** — the row shows what the background is now (None, Still photo or Animated GIF) and a **Gallery ›** button. The gallery is where you choose, add and remove a background (see [Gallery](#gallery) below). A still picture is scaled down to 1024 px and stored in `%APPDATA%\FusionDesk` as `bg-normal.jpg` or `bg-game.jpg`; an animated GIF is kept as it is, as `bg-normal.gif` or `bg-game.gif`, and plays at its own speed. Removing the background does not delete the originals in your folder. A copy of the photo and of `settings.ini` is also kept in `%LOCALAPPDATA%\FusionDesk\backup`: if the settings folder disappears or the settings file becomes too small, everything is restored from that copy at startup (the log shows `SETTINGS … restored from the backup`).

In `settings.ini` these are the keys `look.normal.*` and `look.game.*` (`tint` — the colour in `#AARRGGBB` format, `transparency`, `style`, `photo`), and `gallery.folder` (the gallery's folder, when it is not the default).

## Gallery

The gallery keeps the pictures and GIFs you use for backgrounds. Open it with **Gallery ›** in the Background photo row. It has two tabs:

* **Photos** — JPEG, PNG and BMP pictures, in the folder `Pictures\FusionDesk\Photos`.
* **GIFs** — animated GIFs of up to 8 MB and 2048 px, in the folder `Pictures\FusionDesk\GIFs`.

**Add files…** opens a dialog where you can select several files at once and copies them into the tab's folder; the originals stay where they are. A file that is not of the tab's kind, cannot be used as a background, or is too large is left out, and a notice says how many. Each tab opens with its first four pictures as thumbnails; a click on one makes it the background of the profile you are editing. **View all ›** shows all of the tab's files, eight to a page (‹ and › turn the pages), and a click on any of them does the same. **Open folder** opens the tab's folder in Explorer, and **No background** removes the background of the profile.

The gallery is in `%USERPROFILE%\Pictures\FusionDesk`, on the local disk; its folders are created the first time you open the gallery. To keep it elsewhere, set `gallery.folder` in `settings.ini` to the folder's full path; the tabs are then the `Photos` and `GIFs` subfolders of that folder.

## Win key

* **One press of Win** opens the island's menu, a second press closes it. It works while the island is shown and no full-screen game is running. In a game, Win opens the Windows Start menu as usual.
* A menu opened with the key does not close by itself until the cursor has been over the island. It can be closed with Win, Esc, a click in another window, or Alt+Tab. Esc works step by step: first it clears the search, then closes the chevron panel, the colour wheel, the Appearance page and, finally, the menu itself.
* **Win + a key** (Win+E, Win+D, Win+R, Win+Shift+S and others) works as in Windows; the Start menu does not open in that case.
* On by default. To turn it off: Settings (⚙) → Island → "The Win key opens the island's menu". After that, Win opens the Windows Start menu again. FusionDesk does not need to be restarted.
* How it works: a low-level keyboard hook (`WH_KEYBOARD_LL`). It sees every key press, but it remembers only the state of the Win keys. Text and other keys are not recorded anywhere.

## Windows taskbar

Hidden by default. Switch it in Settings (⚙) → Taskbar → "Hide the Windows bottom bar". The island replaces the bar.

* While the taskbar is hidden, FusionDesk keeps the work area at full-screen size, so windows use the full height. If Windows shows the taskbar again, FusionDesk hides it again (checked once a second).
* The original work area is saved in the settings (`bar.wa`). When the option is turned off and when FusionDesk exits, the taskbar comes back.

## Games

* In a full-screen game the small island becomes more transparent, and a click does not open the menu. Win is not intercepted either. You can still expand the island by holding the cursor over it for about 0.35 seconds.
* By default, the system load readings are shown only in a full-screen game (the "In games" mode). The "Always" mode (the arrow under "Show system load") shows them all the time.
* A game is either an app that Windows considers to be running in exclusive full-screen Direct3D mode, or a pop-up window that covers the whole current monitor without being maximised. Game pop-up windows (SDL, Unity, Source 2) are recognised even if their window style has title-bar traits.
* Ordinary programs are not counted as games, even when they are stretched to the full screen without a frame: browsers, Electron apps, WinForms and Store apps, File Explorer and the console. Switching into and out of game mode is written to the log (`GAME on/off`).

## Notifications from pinned apps

* If a pinned app writes an unread count into its window title (for example, "(3) Discord"), the island shows its name and "Unread: 3" for 5 seconds. The check runs every 2 seconds.
* Only the number in the title is read. The program cannot see messages or their text.
* A notification appears only when the number has gone up. The first reading after startup just remembers the current numbers, so old messages do not pop up.
* Not every program puts a count in its title. If it does not, you will get no notifications from that program.

## Settings (⚙ on the island)

The **⚙** button on the island opens the settings window. Every change is saved and applied at once; press **Esc** or **✕** to close it. The tray icon has a short menu with "Settings…" and "Exit", but the tray is hidden along with the taskbar, so the ⚙ button is the main way in.

* **Island** — Dynamic Island on/off, system load in the island, the Win key switch, the island's height (26, 34, 42 or 50 px), its top margin (0–30 px) and its horizontal shift (left, centre or right). Also: "Shrink the island to a dot when idle" (on by default: after 20 s without the pointer or playback the island becomes a small dot); "Night mode: darker, smaller" (off by default: from 22:00 to 07:00 the island is darker and the collapsed island is smaller; the hours are `island.night.from` and `island.night.to` in `settings.ini`); and the "Appearance animation" chips (Default, Spring, Shutter or Fade). Saved between launches.
* **Taskbar** — hide the Windows bottom bar (the island replaces it); taskbar styling and its style (Windows, Clear, Coloured, Blur or Acrylic); a style for a maximised window ("As usual" keeps the same style); the tint colour and its opacity.
* **Island widgets** — turn on "Disks" or "Device charges" (see below). They show under the island, not on the desktop.
* **Look** — the accent colour.
* **General** — Start with Windows: a Task Scheduler task at logon (with a 20-second delay) and a watchdog task that starts the program every 5 minutes if it is not running, for example after a crash. "Exit" remembers that the program was closed on purpose, so the watchdog does not start it again. Check for updates: once a day FusionDesk asks GitHub whether a newer release exists; if one does, the window shows "Update available: vX.Y.Z" as a banner that opens the download page. Untick the switch to stop the checks. Also the settings folder and "Exit", which brings back the Windows taskbar.

## Widgets: disks and device charges

* The **Widgets ›** row in the expanded island opens two cards under it: the disks with their free space, and the device charges. Hover the island, then the row on the right. Turn each card on or off in Settings (⚙) → Island widgets. Both are off by default.
* The device card lists the laptop's battery as "This PC", if there is one; the devices that Windows reports a battery for, such as Bluetooth and HID devices; the SteelSeries Arctis Nova 5 and Nova 5X headsets, read from their base station; and Bluetooth LE devices that offer the standard battery service. It shows up to four devices. A charge of 20 % or less is drawn in red, unless the device is charging. A device that is charging is marked as such.
* The devices are read once a minute, and only while the cards are open. The disks card lists up to four fixed drives.
* A device that shows its charge only in its own app (for example, a wireless keyboard with a USB receiver) is not listed, because Windows does not receive its charge. When no device reports one, the card says so.

## Launch and files

```powershell
bin\FusionDesk.exe
```

* Settings: `%APPDATA%\FusionDesk\settings.ini`
* Log (start, exit, errors): `%APPDATA%\FusionDesk\log.txt`. The `SETTINGS` line at the start of each run shows how many settings were loaded, whether they were restored from the backup, and whether a photo is set. If there is no settings file and no backup either, the program warns you in the tray and uses the default settings.
* Backups: `%LOCALAPPDATA%\FusionDesk\backup` (settings.ini and the photo).
* "Closed by user" flag: `%APPDATA%\FusionDesk\stopped.flag`. The Exit item sets it, and a normal launch clears it.
* Starting it again just shows a message that the program is already running. Launches by the scheduled tasks (at logon and by the watchdog) stay silent in that case.

## Build

Nothing needs to be installed: the C# compiler built into Windows is used. Close FusionDesk before building, otherwise the running exe will block the file from being overwritten.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

A one-command build check: it builds the program, starts it as it starts at logon, and reads the log (whether it started, which settings and photo were loaded, and whether there are errors). It also saves a snapshot of the island to the temporary folder.

```powershell
powershell -ExecutionPolicy Bypass -File check.ps1
```

## Installing on another computer

`FusionDeskSetup.exe` (from the GitHub release) downloads `FusionDesk.zip` itself, checks its checksum (SHA-256, built into the installer), and:

* installs the program to `%LOCALAPPDATA%\FusionDesk`;
* writes the default look (`template\settings.ini`) if there are no settings yet; an existing `settings.ini` is left alone;
* if a `profile` folder is next to it (your `settings.ini`, `pinned.txt` and `bg-*` photos), copies its files over the installed ones, so your personal look is carried over. This folder is not published on GitHub;
* turns on starting with Windows (the "FusionDesk" and "FusionDesk watchdog" tasks, as the "Start with Windows" switch in Settings) and opens the program.

The installer is not signed, so Windows SmartScreen may show a warning. It always installs the latest release, so it has no update check of its own.

Command-line switches: `/silent` (no window), `/noautostart`, `/nolaunch`, `/dir:<folder>`, `/settings:<folder>`, `/profile:<folder>`, `/zip:<archive on this computer>`, `/url:<archive address>`. Log: `%TEMP%\FusionDeskSetup.log`. Exit codes: 0 — done; 1 — the archive was not downloaded or not found; 2 — the checksum does not match; 3 — the archive is damaged; 4 — a file could not be written; 5 — other error.

### Releasing

`release.ps1 -Owner <GitHub username>` builds three files into `dist\`: `FusionDesk.zip`, `FusionDeskSetup.exe` and `SHA256SUMS.txt`. The archive address built into the installer is `https://github.com/<username>/FusionDesk/releases/latest/download/FusionDesk.zip`. Upload all three files to the release. After any change to the program, run `release.ps1` again and publish the new installer: the checksum is built into the installer, so an old installer will not accept a new archive.

## Uninstalling

Double-click `Uninstall FusionDesk.cmd` (`uninstall.ps1` must be in the same folder). The script first shows what it finds and asks for confirmation. It:

* removes the `FusionDesk` and `FusionDesk watchdog` startup tasks and the registry startup entry, if there is one;
* closes the program;
* shows the Windows taskbar again, restores the work area that FusionDesk saved in `bar.wa`, and resets the taskbar colour;
* deletes the folders `%LOCALAPPDATA%\FusionDesk` (the program and its backups) and `%APPDATA%\FusionDesk` (settings, photos, log), and leftover installer files in `%TEMP%`.

Before deleting, your settings and photos are saved to a `FusionDesk-backup-….zip` archive on the desktop. At the first prompt, type **y** (yes) to continue; any other answer cancels. At the second prompt, type **n** (no) to skip the archive. You can also run `uninstall.ps1 -NoBackup` to skip the archive, or `uninstall.ps1 -DryRun` to see what would be removed without changing anything.

## Limitations

* The tray is hidden along with the taskbar, so programs from the tray are gathered in the chevron ^ panel of the island's menu. System icons (Wi-Fi, sound, battery, clock) are not shown there. The FusionDesk icon is in the tray, but since the tray is hidden, the settings open with the ⚙ button on the island. The menu that Windows shows on a right-click on a program's tray icon (its own items, such as "Exit") is not reproduced here: a right-click in the chevron panel gives a list of FusionDesk actions. The full menu of a program can only be reached from the real tray, which is currently hidden.
* Programs with no window (only a tray icon) cannot be opened: FusionDesk cannot click the icons of other programs, so such rows are dimmed. The list is built from Windows' records of tray icons, so a program that has removed its icon may stay in the list while it is running.
* Not implemented: the notification centre, calendar, brightness, airplane mode and night light. They are not in the quick switches.
* Message notifications are shown only for apps that write an unread count into the window title. The program cannot read Windows messages or the notification centre.
* Wi-Fi and Bluetooth switch at once: turning Wi-Fi off cuts off the internet.
* For some apps Windows does not provide an icon; a letter on a coloured background is shown instead.
* The app list is re-read at most once every 5 minutes, when you open the menu, so new programs appear without a restart.
* If FusionDesk crashes, the taskbar stays hidden. Starting FusionDesk hides it again. To bring the taskbar back, open Settings (⚙) → Taskbar and untick "Hide the Windows bottom bar".

## Taskbar styling

The Taskbar modes (Transparent, Coloured, Blur, Acrylic) apply only to the taskbar while it is shown. On Windows 11 the taskbar is drawn with XAML, and this method cannot recolour it. That is why the taskbar is hidden by default.

## TranslucentTB and Rainmeter

FusionDesk does not use or require them. If they still start with Windows, turn off their startup in Task Manager → "Startup apps".

## Experimental

The `native\` folder contains FusionTap: an attempt to make the Windows 11 taskbar transparent from inside `explorer.exe` (a XAML module loaded through XAML diagnostics). The program does not load it yet (the sources have no call to `InjectTap`), so it is not included in `build.ps1`. It is built separately with `native\build-native.cmd`, which needs Visual Studio with C++.
