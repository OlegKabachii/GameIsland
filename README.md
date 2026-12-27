<p align="center"><img src="GameIsland.png" width="96" alt="Game Island icon"></p>

# Game Island

**Launch a Steam game without leaving the Windows 11 taskbar.** Hover over the pinned gamepad and a row of
installed games slides out beside it. Click a game to launch it through Steam, or move away to collapse the row.

[Download for Windows](https://github.com/OlegKabachii/GameIsland/releases/latest) · [Українська](README.uk.md)

## Get started

1. Download **GameIsland-windows.zip** from Releases and extract it to a folder you plan to keep.
2. Right-click **GameIsland.exe** in File Explorer and choose **Pin to taskbar**.
   On some Windows builds this option is under **Show more options**.
3. Run **GameIsland.exe** once. A gamepad appears in the system tray.
4. Drag the pinned button to the spot you want, then hover over it for about a quarter of a second.
   Hover over a game to see its name. Use the mouse wheel to scroll a long library.

For automatic startup, press **Win + R**, enter **shell:startup**, and place a shortcut to GameIsland.exe there.
The portable build does not add one automatically. If you move the executable, pin it again.

## Where the games come from

Game Island reads the current user's Steam installation path, libraryfolders.vdf and local appmanifest files.
It checks installation flags and directories, sorts by last play time and uses icons from the Steam cache.
A missing icon falls back to the first letter of the title. Launching a game uses Steam's rungameid protocol.

The launcher needs no Steam API key or separate login. Steam handles sign-in, updates and game launches.
No game artwork, accounts or library data are bundled. Windhawk is not required.

## Controls and limits

- The tray menu is in Ukrainian. **Оновити ігри** refreshes the list and **Вийти** quits.
  The library also refreshes every 45 seconds while the row is closed.
- The row temporarily covers neighboring buttons. Move away to use those buttons again.
- Designed for the primary, bottom-aligned Windows 11 taskbar. The launcher uses Windows UI Automation
  to locate its pin and checks for the GameIsland tooltip. Explorer updates can affect detection.
- Steam manifests can include software. Blender and Steamworks Common Redistributables are excluded.
- This is an unsigned preview build. The release includes a SHA-256 checksum.

To remove Game Island, quit from the tray, unpin it, remove any startup shortcut you added and delete the executable.

## Build from source

Use Windows 11 x64 with the .NET Framework 4.8 runtime and its built-in C# compiler.
Run the following from the source directory in PowerShell.

~~~powershell
.\build.ps1
.\GameIsland.exe --check | Out-String
~~~

The check prints local game titles, Steam launch URLs and cached icon widths without starting a game.
It expects readable cached icons. Review the output before sharing it.

Game Island is an independent project and is not affiliated with Valve or Microsoft.
