# Switchyard Link

[![License: MITNC-1.0](https://img.shields.io/badge/License-MITNC--1.0-red.svg)](https://github.com/the-shop/mitnc/blob/main/LICENSE)

**Download:** [railroadermods.com/mod/switchyardlink](https://railroadermods.com/mod/switchyardlink) (virus-scanned releases), or install and keep it updated with the [Switchyard mod manager](https://github.com/jamesplotts/switchyard).

A Railroader 0.6 mod that tells you, inside the game, when your mods have updates, and lets you queue them.

Railroader keeps every mod's files open while it runs, so mods can't be updated mid-game. Switchyard Link asks the [Switchyard mod manager](https://github.com/jamesplotts/switchyard) on your computer to install the updates you pick **as soon as you quit the game**. It can also start Railroader again through Steam afterwards.

![Switchyard Link in Railroader, showing a new mod on railroadermods.com](docs/in-game.png)

## Using it

1. Install [Switchyard](https://github.com/jamesplotts/switchyard/releases/latest) (version 0.4.0 or newer) and keep it running while you play.
2. When updates are available, a notice appears in the lower-right corner: **"3 mod updates available"**. Click it.
3. Tick the updates you want and press **Update … when I quit**. Optionally tick **Start Railroader again after updating**.
4. Quit Railroader (or press **Quit Railroader now and update**). Switchyard installs the updates and keeps a backup of each old version, so you can roll back in Switchyard.

Click the **x** beside the notice to hide it until the next time you start the game.

### Watch folder downloads

When you have a **Mod Download Watch Folder** configured in Switchyard (0.6.1+), Switchyard Link automatically notices any viable mod `.zip` files waiting there — including DLL updates held while Railroader is running — and shows a notice in the corner (**"2 downloaded mod zips ready"**). Open it to queue individual zips or **Install all when I quit**, and Switchyard installs them as soon as Railroader closes.

### New mods

Switchyard remembers which mods were on [railroadermods.com](https://railroadermods.com/) at its last check. When new ones have been posted since, a second notice appears above the updates one: **"2 new mods on railroadermods.com"**. The window lists them with **View in Switchyard** (which asks Switchyard to open its Discover tab showing a brief description and a link you can click) and, for repo-linked mods, **Install when I quit** (Switchyard adds the mod and installs it along with any updates when you close the game). **Dismiss** (or the x on the notice) clears the list.

### Without Switchyard

If Switchyard isn't running, the mod says so and does nothing else. If you start Switchyard while the game is running, the mod notices within 30 seconds.

## Privacy

The mod only talks to Switchyard on your own computer (`http://127.0.0.1`). It never connects to the internet or opens external URLs itself — Switchyard handles all checking and opens its own local Discover tab when you click **View in Switchyard**.

## Building

Copy `Paths.user.example` to `Paths.user`, set `GameDir`, then `dotnet build SwitchyardLink/SwitchyardLink.csproj` (Debug deploys to `Documents/Railroader/ModDev/SwitchyardLink`; `-c Release` makes `bin/SwitchyardLink_<version>.zip`).

## Changelog

### 0.3.3 (2026-12-31)
- **Upload-only site mods**: Only show **Install when I quit** for new railroadermods.com mods that have a linked Git repository; direct-upload mods still show **View in Switchyard** so you can open their page without hitting a queue error.
- **Mid-session new-mod badge**: Reset the new-mods corner badge when brand-new mods appear during an active game session instead of keeping it hidden after opening the window once.

### 0.3.2 (2026-12-26)
- **Main Menu quit**: Do not offer to save the game when clicking **Quit Railroader now and install** from the Main Menu (only offer **Save & Quit** when a standard singleplayer/host railroad is loaded).

### 0.3.1 (2026-12-15)
- **Switchyard self-update notices**: Shows an in-game notice when a new version of the Switchyard mod manager itself is available, with **Update Switchyard** (tells Switchyard to download and restart itself over localhost) and **Open Switchyard** buttons.
- **Save prompt before quitting**: Clicking **Quit Railroader now and install** while a railroad is loaded now offers **Save & Quit** (using Railroader's own save flow), **Quit Without Saving**, or **Cancel** instead of closing immediately.

### 0.3.0 (2026-12-15)
- **Watch folder downloads**: Shows an in-game notice when viable mod `.zip` files are waiting in Switchyard's Watch Folder (including DLL updates held while Railroader runs) and lets you queue them to install when you quit (individually or **Install all when I quit**).
- Heartbeats now receive live status updates every 10 seconds so newly dropped watch-folder zips appear in-game automatically.

### 0.2.1 (2026-12-13)
- **View in Switchyard** replaces direct external browser launches: clicking it sends a localhost request to Switchyard, which opens its Discover tab with a brief description and clickable link to the mod on railroadermods.com.
- Removed all `Application.OpenURL` calls from the mod.

## License

[MIT + NO CLAUDE (MITNC-1.0)](LICENSE)
