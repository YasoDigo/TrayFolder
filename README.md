<p align="center"><img src="docs/icon.png" width="96" alt="Tray Folder"></p>

<h1 align="center">Tray Folder</h1>

<p align="center">Sorts the tray icons that fill up Windows 11's hidden icons menu (^) into folders.<br>English | <a href="README.tr.md">Türkçe</a></p>

<p align="center"><img src="docs/panels.png" alt="The panels of three folders and the right-click menu"></p>

Each folder sits on the taskbar with its own icon. A click opens a small panel with the **real** tray icons of the programs in it:

- **Left click:** a left click on the program's tray icon, even when that icon is hidden inside ^.
- **Right click:** the program's own menu, opened where you clicked.
- **Double click:** the program's main window.
- Clicking the tile of a closed program starts it.

Programs without a tray icon can be added too: Start menu apps, `.exe` files and shortcuts.

The **Icons** page of the editor shows each item's saved icon, how it looks now and which program it is linked to. A wrong one can be replaced (a picture file, the program's own icon, another tray icon) or thrown away and read again.

<p align="center">
  <img src="docs/editor.png" width="420" alt="Editor: folders">
  <img src="docs/icons.png" width="420" alt="Editor: icons">
</p>

<sub>Pictures use example folders.</sub>

## Install

1. Download `TrayFolder-x.y.z-setup.exe` from [Releases](../../releases) and run it. It installs for your account only, without administrator rights. A newer version is installed over the old one and keeps your folders.
2. It is not code-signed, so SmartScreen may warn you: *More info*, then *Run anyway*. You can compare the file with `SHA256SUMS.txt`.
3. If the folder icon ends up inside ^, drag it onto the taskbar. Its right-click menu opens the editor (*Edit folders*) and turns on starting with Windows (*Start with Windows*).

Rather not install it? `TrayFolder-x.y.z-win-x64.zip` holds the same program: unpack it somewhere you can write to (not `Program Files`: settings are kept next to the exe) and run `TrayFolder.exe`.

.NET is inside the exe, so nothing else is needed. The app does not use the internet. It speaks English and Turkish: it follows Windows, or choose one under *Language* in the right-click menu.

## How it works

- **The hidden ^ menu:** when you click a hidden icon in the panel, ^ is opened unseen (UI Automation), the icon is clicked there, and the menu is closed without taking the focus, so the window or menu the program opened stays in front. For a right click the icon gets the keyboard focus and the menu key; the program's menu is then moved to where you clicked.
- **Matching icons:** Windows keeps a record of every tray icon under `HKCU\Control Panel\NotifyIconSettings`. Live icons are matched to it by the first words of the tooltip, then the first part of the program's name, then the outline of the picture (not its colour). There are no rules for particular programs.
- **If it is cut short:** should the app die while ^ is unseen, a small guard process (`--guard`) makes the menu visible again.
- **News dots:** new notifications in the Action Center, an unread count in the tooltip ("WhatsApp (3)"), or a tray icon that differs from its normal look.
- **Games and full screen:** reading the hidden menu takes the focus for a moment. Background work therefore stops completely while something covers the whole screen, on the lock screen and in presentation mode; otherwise it runs only after a minute without mouse, keyboard or controller input, and stops at the first touch.

## Build

Needs the .NET 10 SDK and Windows 10 19041 or later.

```powershell
.\build.ps1        # → .\build\TrayFolder.exe
.\pack.ps1         # → .\dist\ (setup.exe, needs NSIS, and zip)
```

`build\TrayFolder.exe --selftest` runs the tests; the result is in `log.txt` next to the exe. Pushing a tag that equals the project's version (such as `v0.8.0`) makes GitHub Actions build the installer and the zip and attach them to a draft release. More, in Turkish: [README.tr.md](README.tr.md).

## Limits

- Written for Windows 11's taskbar. The hidden menu is built differently in Windows 10.
- A program whose icon can be told apart neither by name nor by shape is linked once its icon has been seen.

## License

[MIT](LICENSE)
