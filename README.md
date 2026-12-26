<p align="center">
  <img src="site/assets/icon-512.png" width="128" height="128" alt="Lanes app icon">
</p>

<h1 align="center">Lanes</h1>

<p align="center"><b>Run multiple Claude accounts side by side on macOS and Windows.</b><br>
Work, personal and client accounts, each in its own Claude window, with its own folder, Dock icon and Claude Code sessions.</p>

<p align="center">
  <a href="https://github.com/UmutKDev/Lanes/releases/latest"><img alt="Latest macOS release" src="https://img.shields.io/github/v/release/UmutKDev/Lanes?filter=v*&label=macOS&color=2f62d8"></a>
  <a href="https://github.com/UmutKDev/Lanes/releases?q=%22Lanes+for+Windows%22"><img alt="Latest Windows release" src="https://img.shields.io/github/v/release/UmutKDev/Lanes?filter=windows-v*&label=Windows&color=8f3fd0"></a>
  <a href="https://github.com/UmutKDev/Lanes/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/UmutKDev/Lanes/total?color=e2662a"></a>
  <a href="LICENSE"><img alt="MIT License" src="https://img.shields.io/github/license/UmutKDev/Lanes?color=1f9d55"></a>
  <a href="https://github.com/UmutKDev/Lanes/stargazers"><img alt="GitHub stars" src="https://img.shields.io/github/stars/UmutKDev/Lanes?style=social"></a>
</p>

<p align="center">
  <a href="https://umutkdev.github.io/Lanes/"><b>Website</b></a> ·
  <a href="https://github.com/UmutKDev/Lanes/releases/latest/download/Lanes.dmg"><b>Download for Mac</b></a> ·
  <a href="https://github.com/UmutKDev/Lanes/releases?q=%22Lanes+for+Windows%22">Windows</a> ·
  <a href="https://umutkdev.github.io/Lanes/assets/lanes-promo.mp4">Demo video</a> ·
  <a href="README.tr.md">Türkçe</a>
</p>

<p align="center">
  <a href="https://umutkdev.github.io/Lanes/assets/lanes-promo.mp4"><img src="site/assets/lanes-demo.gif" width="880" alt="Lanes demo: three Claude accounts open side by side in their own colored windows, managed from the Lanes menu bar panel."></a>
</p>

## Why Lanes?

The Claude desktop app holds one account at a time. If you have a work plan and a personal plan, or a separate account for each client, switching means signing out, waiting for an email code and signing back in.

Lanes opens a separate copy of Claude for every account, each with its own data folder. Every account stays signed in, next to the others. You switch with a click in the menu bar or a global shortcut, and Claude Code sessions stay with the account they belong to.

Lanes never reads, stores or moves credentials, cookies or Keychain entries. You always sign in inside Claude's own window or the `claude` command.

## Features

- **A separate Claude for each account.** Every account opens in its own window with its own folder. Give it a color and its copy of Claude gets its own colored Dock icon, or hide it from the Dock.
- **Menu bar panel and main window.** All accounts at a glance. Open one or bring it to the front with a click. The menu bar icon shows the account of the Claude window in front.
- **Claude Code per account.** Start Claude Code with an account in Terminal, in a folder you choose or in a new worktree. Sessions and projects are listed per account, and a session can continue with another account. You get a notification when Claude Code finishes or asks for approval.
- **Link routing.** `claude://` links go to the account you pick, by rules on time, day and the app that sent them. Sign-in links are never rerouted.
- **Everyday helpers.** Global shortcuts that need no extra permission, a Command Palette, scenes that open several accounts in one click, and a timesheet per account and project.
- **Setup and Health.** Lanes can install what is missing (the Claude app, Claude Code, permissions) from inside the app, and the Health page shows that everything is in place. Nothing is installed until you press a button.
- **Getting Started tour.** The first launch walks you through setup, permissions and your first account.
- **Browser extension.** Switch claude.ai accounts in one click in Safari, Chrome and Edge. Each account's session is kept in your Keychain, the page and tab take the account's color, and the message you were typing moves to the new account. Accounts with the same email take their Lanes name and color, and "Open on Desktop" opens the same account's Claude app.
- **English and Turkish.** Change the language in Settings.

## Install

### macOS

Download the [latest DMG](https://github.com/UmutKDev/Lanes/releases/latest/download/Lanes.dmg) and drag Lanes to your Applications folder. Or use Homebrew:

```sh
brew install --cask umutkdev/lanes/lanes
```

Requires macOS 26 or later and the [Claude desktop app](https://claude.ai/download). Lanes is signed with Developer ID, notarized by Apple, and updates itself with Sparkle, so `brew upgrade` leaves it alone.

### Windows

Download `Lanes-Setup-x64.exe` (or `Lanes-Setup-arm64.exe` on ARM) from the newest [Windows release](https://github.com/UmutKDev/Lanes/releases?q=%22Lanes+for+Windows%22) and run it. Each account gets its own taskbar button with its own colored icon. Details: [LanesWindows/README.md](LanesWindows/README.md) (in Turkish).

### Browser extension

- **Safari:** included in Lanes for Mac. Turn it on in Safari > Settings > Extensions.
- **Edge:** [Edge Add-ons](https://microsoftedge.microsoft.com/addons/detail/lanes/oibhpcchenilokfnhhdlfbconbieibgd)
- **Chrome:** the same extension ships inside Lanes and can be loaded from the Integrations page.

## FAQ

**Can I use two Claude accounts at the same time?**
Yes. That is exactly what Lanes does. Each account runs in its own Claude window with its own data folder.

**Is it free?**
Yes. Lanes is free and open source under the MIT license.

**Why is Lanes not on the Mac App Store?**
Lanes copies and re-signs the Claude app and uses Accessibility and Apple Events. The App Store sandbox does not allow that. A small "Lanes for Safari" app that carries only the Safari extension is being prepared for the App Store. Details: [docs/app-store.md](docs/app-store.md)

**Where is the user guide?**
[docs/kullanim-kilavuzu.md](docs/kullanim-kilavuzu.md) (in Turkish). The short version: add an account, choose a name and color, and sign in with your email in the new window. Do not click the link in the sign-in email, because it opens in the main account's window. Type the code instead.

**I found a bug.**
In Lanes, open Settings > Advanced > "Prepare Diagnostics", then [open an issue](https://github.com/UmutKDev/Lanes/issues/new/choose) and paste the report. Account names are replaced with "Account 1, Account 2".

## Privacy

Everything Lanes reads, writes and sends is listed on one page inside the app. In short:

- **Reads:** the command line of running Claude processes (environment variables dropped), Claude's location and version, which app opened a `claude://` link, and the process id of the app in front. From Claude Code's `.claude.json`, the signed-in account's email, name, organization and account id; from the Claude app's `config.json`, only the account id (`lastKnownAccountUuid`), to check whether Claude Code uses the same account. Sign-in tokens in that file are not used or stored.
- **Writes:** the account list and its backup, account folders (Claude writes inside them), Terminal command files, the diagnostic report and each account's copy of Claude, all under `~/Library/Application Support/Lanes`. Account names and a short description go to the Spotlight index.
- **Sends:** a "reopen" command to Claude to bring a window to the front, `claude://` links to the account picked by your rules (never sign-in links), and the update check against this repository's GitHub Releases. When you press "Install" on the Setup page, Lanes downloads and runs Claude Code's official install script from claude.ai. Other than that, the update check is Lanes' only network request.
- **Browser extension:** works only on claude.ai. To recognize the account it reads only name, email, organization and plan from `/api/account`, never chats. Each account's claude.ai cookies are kept in your Keychain and never sent to any server. [Full privacy policy](docs/privacy/browser-extension.md).
- **Never touches:** credentials, cookies and Keychain entries of the desktop app, chats, Claude's settings files (apart from the account id above) and the contents of account folders.

## Building from source

You need macOS 26 or later, Xcode 26 or 27 and XcodeGen. CI builds every change with Xcode 27.0, 27.1 and 26.6.

```sh
brew install xcodegen
make open
```

`make open` generates the Xcode project from `project.yml` and opens it. The project file is not checked in; `project.yml` is the single source.

To sign with your own team, copy `Config/Local.xcconfig.example` to `Config/Local.xcconfig` and add your team id. It also builds without one, but macOS then asks for Automation permission again after every build. Only Debug builds read this file.

Tests: `make core-test` (the `LanesCore` package also builds and runs on Linux). Safari extension tests: `node --test LanesSafari/Tests/*.test.js`.

Release steps (`make release`, the GitHub Actions Release workflow and the signing setup) are described in the [Turkish README](README.tr.md#sürüm).

### Project layout

| Folder | Contents |
| ------ | -------- |
| `Packages/LanesCore` | Logic with no AppKit dependency: profiles, launch plans, process arguments, `claude://` routing rules and the diagnostic report. Builds and runs tests on Linux too. |
| `Lanes/App` | App entry, shared state, window routing. |
| `Lanes/Tray` | Menu bar icon and panel. |
| `Lanes/MainWindow` | Main window: sidebar, account page, settings. |
| `Lanes/Platform` | The layer that talks to macOS: launching Claude, finding running windows, Apple Events, clones, signing. |
| `Lanes/Shared` | Shared pieces: settings keys, account colors, design system. |
| `LanesSafari` | Safari extension. `Resources` holds the web part; the Swift part only uses the Keychain and the account list Lanes shares. |
| `LanesChrome`, `LanesBrowserHost` | Chrome/Edge extension and its native messaging host. |
| `LanesForSafari` | The "Lanes for Safari" Mac App Store app, which carries only the Safari extension. |
| `LanesWindows` | Windows version (C# and .NET 10). |
| `Casks` | Homebrew cask. This repository doubles as the tap. |
| `Config` | Signing settings (Debug and Release) and Developer ID export options. |
| `site` | The [website](https://umutkdev.github.io/Lanes/), published by the Pages workflow. |
| `marketing/promo` | Source of the demo video, README image and social preview. `node marketing/promo/render.mjs` renders them. |
| `scripts` | Release, App Store and secrets scripts, and the app icon generator. |

## Contributing

Bug reports, ideas and pull requests are welcome. See [CONTRIBUTING.md](CONTRIBUTING.md). If Lanes saves you time, a star helps other people find it.

## License

Lanes is released under the [MIT license](LICENSE). Lanes is an independent project and is not affiliated with Anthropic. Claude is a trademark of Anthropic.
