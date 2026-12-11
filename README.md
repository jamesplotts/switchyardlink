# Switchyard Link

**Download:** [railroadermods.com/mod/switchyardlink](https://railroadermods.com/mod/switchyardlink) (virus-scanned releases), or install and keep it updated with the [Switchyard mod manager](https://github.com/jamesplotts/switchyard).

A Railroader 0.6 mod that tells you, inside the game, when your mods have updates, and lets you queue them.

Railroader keeps every mod's files open while it runs, so mods can't be updated mid-game. Switchyard Link asks the [Switchyard mod manager](https://github.com/jamesplotts/switchyard) on your computer to install the updates you pick **as soon as you quit the game**. It can also start Railroader again through Steam afterwards.

## Using it

1. Install [Switchyard](https://github.com/jamesplotts/switchyard/releases/latest) (version 0.3.0 or newer) and keep it running while you play.
2. When updates are available, a notice appears in the lower-right corner: **"3 mod updates available"**. Click it.
3. Tick the updates you want and press **Update … when I quit**. Optionally tick **Start Railroader again after updating**.
4. Quit Railroader (or press **Quit Railroader now and update**). Switchyard installs the updates and keeps a backup of each old version, so you can roll back in Switchyard.

Click the **x** beside the notice to hide it until the next time you start the game.

### Without Switchyard

If Switchyard isn't running, the mod compares your installed mods with [railroadermods.com](https://railroadermods.com/) and lists the ones with newer versions, with a button to open each mod's page. If you start Switchyard while the game is running, the mod notices within 30 seconds.

## Privacy

The mod only talks to Switchyard on your own computer (`http://127.0.0.1`) and, when Switchyard isn't running, downloads the public catalog from `https://railroadermods.com/mods.json`. It sends nothing about you or your game.

## Building

Copy `Paths.user.example` to `Paths.user`, set `GameDir`, then `dotnet build SwitchyardLink/SwitchyardLink.csproj` (Debug deploys to `Documents/Railroader/ModDev/SwitchyardLink`; `-c Release` makes `bin/SwitchyardLink_<version>.zip`).

## License

MIT
