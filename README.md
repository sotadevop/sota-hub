# SotaHub

Installs and updates sota's apps and Minecraft mods. Two native apps: one for Windows 11, one for macOS 27 on Apple silicon.

## What it does

- **Shows the apps made for this computer.** It looks through all of sota's public repositories on GitHub, so a new app appears by itself. Nobody needs an account.
- **Install, update and uninstall** with one click, with a download bar that can be cancelled.
- **Every version**, chosen per app: follow the newest stable or beta, or stay on one version, for example 1.0.1. Going back to an older one works too.
- **Update by itself**, per app, unless it stays on one version: checked when SotaHub starts and every hour while it is open.
- **Finds apps you installed by hand** and offers updates for them.
- **Minecraft mods**, in the instances of [Prism Launcher](https://prismlauncher.org) that use Fabric. More below.
- **Updates itself.** A bar at the top says when a new SotaHub is ready. One click replaces it and starts the new version. SotaHub only takes a version that sota signed with a key that isn't on GitHub.
- **Safe downloads.** A file is only installed when its checksum matches the one GitHub calculated. Until then the old version stays.
- **Never in the way of other programs.** On Windows, SotaHub doesn't install into a folder that has other files in it, and asks before it replaces a program it doesn't know. On the Mac, it doesn't replace another app with the same name. What you uninstall goes to the Recycle Bin or the Trash, so you can get it back.

No administrator rights are needed.

| | Windows | Mac |
| --- | --- | --- |
| Apps go to | `%LOCALAPPDATA%\Programs\<name>` | the Applications folder |
| Choices are kept in | `%LOCALAPPDATA%\SotaHub\settings.json` | `~/Library/Application Support/SotaHub/settings.json` |

## Install on Windows

1. Open `SotaHub.Setup.exe` from the latest release. It isn't signed (that needs a paid certificate), so Windows may warn. Click **More info**, then **Run anyway**.
2. Click **Install**. SotaHub goes to `%LOCALAPPDATA%\Programs\SotaHub` and into the Start menu, for your Windows account only.

If you used the single `SotaHub.exe` before, your settings and sign-in are kept. Delete the old file afterwards, so you don't open it by accident. The single file still works without installing, and SotaHub uses it to update itself.

**Uninstall** it under **Settings > Apps > Installed apps**. You choose what goes:

- **Only SotaHub:** the program, its Start menu entry, its settings and the GitHub sign-in. Your apps stay.
- **SotaHub and its apps:** also the apps on SotaHub's list, except ones you built yourself. They go to the Recycle Bin. What you made with them stays, and so do Minecraft mods in Prism.

If SotaHub has put replaced mod files aside, it asks whether to keep them.

## Install on a Mac

1. Open `SotaHub.dmg` from the latest release and drag **SotaHub** onto **Applications**.
2. Open it. SotaHub isn't notarized by Apple (that needs a paid developer account), so macOS blocks the first start. Open **System Settings > Privacy & Security**, scroll down and click **Open Anyway**.
3. If macOS later stops SotaHub from changing an app, allow it under **Privacy & Security > App Management**.

Apps that SotaHub installs open without step 2. SotaHub checks each file against GitHub's checksum and the app's signature, but Apple hasn't checked these apps. So whoever controls the GitHub account decides which apps get installed. Only SotaHub itself also needs sota's signature.

## Remove SotaHub from a Mac

Open **SotaHub > Settings** and click **Remove SotaHub…**. Dragging it to the Trash works too, but leaves its settings and the GitHub sign-in behind.

- **Only SotaHub** removes the program, its settings, the sign-in and the permissions you gave it. Your apps stay and keep working.
- **SotaHub and its apps** also moves the apps that SotaHub installed to the Trash. Apps you added or replaced by hand stay, and so do things you made with the apps.

The permission you gave on GitHub's side stays, because SotaHub on your other computers uses it too. You can end it under [Authorized GitHub Apps](https://github.com/settings/apps/authorizations).

## Minecraft mods (Windows only)

You choose one Prism instance that the mods go into. SotaHub remembers it, and you can change it any time. If you have only one instance with Fabric, it takes that one.

- **Only versions for the Minecraft of the instance are offered.** Before a mod is put in, SotaHub also checks what the mod itself says it needs, and refuses one that doesn't fit.
- **Missing helper mods are named**, for example Fabric API. You add those in Prism.
- **Nothing is changed while Minecraft is open** in that instance.
- **Mods you added by hand are found too.** If SotaHub replaces or removes a file that isn't on GitHub, it goes to `%LOCALAPPDATA%\SotaHub\Replaced mods`.
- **Copy a world before you go back to an older mod.** A world that was saved with a newer version may lose things or not open any more. SotaHub asks before it goes back, but it doesn't copy worlds.

SotaHub only changes the mods it lists. It never touches worlds, other mods or Prism's own settings. A portable Prism isn't found by itself, so SotaHub asks for its folder.

## Sign in to GitHub (only for sota)

All public apps and SotaHub's own updates come without signing in. Signing in only adds sota's private apps.

1. The first time on a computer, SotaHub asks for a key. That is the client secret of the GitHub App "SotaHub by sota".
2. SotaHub opens GitHub in your browser. You approve there, and SotaHub never sees your password. GitHub sends the browser back to SotaHub on the same computer (OAuth with PKCE).
3. The sign-in and the key are kept in the Windows Credential Manager or the Mac's keychain. The sign-in can only read, only the repositories you chose for the app on [GitHub](https://github.com/settings/installations), and only as long as you allow it.

GitHub requires that key even with PKCE. It isn't in the code or in the finished app, because everybody could read it there. **Sign out of GitHub** also removes the key from the computer.

## Add an app

Every repository counts. The ones that are private only show up for sota, after signing in. An app shows up once it has a release tagged like `v1.2.0`, and the file in the release says which system it is for:

| System | File in the release |
| --- | --- |
| Windows | one `.exe` that runs on its own, named after the app, for example `GroupLauncher.exe` |
| Minecraft with Fabric | one `.jar` named `modid-version+mcversion.jar`, for example `storyquest-1.4.0+mc26.3.jar` |
| Mac | one `.dmg` with exactly one app in it, both with the same name, for example `SSHEdit.dmg` with `SSHEdit.app` |

One release can have both. If there are several files for one system, the one named after the repository counts.

Tick "Set as a pre-release" on GitHub to make a release a beta. The picture is `.github/cover.svg`. A mod without one uses `src/main/resources/assets/<modid>/icon.png`, and its name is the title of the release without the version.

## How it is built

- `src/SotaHub.Core`: finding, downloading, checking and installing. No interface, so it can be tested on its own.
- `src/SotaHub.WinUI`: the Windows interface, made with WinUI 3.
- `installer`: makes `SotaHub.Setup.exe` with [Inno Setup 7](https://jrsoftware.org/isinfo.php), which is free.
- `signing`: makes the update key and signs a release.
- `tests`: tests for the core, and the `.ps1` files, which click through the real app on Windows.
- `mac`: the Mac app, made with SwiftUI. `SotaHub/Core` and `SotaHub/Interface` are split in the same way, and the tests are next to them.

```sh
dotnet test --project tests/SotaHub.Core.Tests
dotnet publish src/SotaHub.WinUI -c Release -o publish
ISCC -DAppVersion=1.2.3 installer/SotaHub.iss
```

The second and third command need Windows, and the third needs Inno Setup 7. GitHub runs all of them on every push (Actions tab, download `SotaHub`).

`mac/build.sh` makes `SotaHub.dmg`. It needs a Mac with Xcode 27. GitHub runs it when something in `mac` changes and for every release, because Mac minutes are expensive.

## Release a new version

1. Raise `<Version>` in `Directory.Build.props` on main. GitHub builds both apps and prepares a draft release.
2. Get the newest main branch and run `signing/release.sh 1.2.3` in the Terminal app on a Mac. It shows what changed, asks for the update key and publishes the release. It needs [GitHub's command line tool](https://cli.github.com), signed in.

The update key is in Apple's Passwords app, never on GitHub. `signing/make-key.sh` made it, and `ReleaseSignature.cs` and `ReleaseSignature.swift` hold its public half, which can only check signatures. So someone who gets into the GitHub account still can't send a bad SotaHub to the people who have it. If the key is lost, everybody has to download one version by hand, with a new key in it.

## License

[GNU General Public License v3.0](LICENSE). You may use, change and share SotaHub, but any distributed version, including a modified one, must be released under the GPL-3.0 with its source code. Microsoft's Windows App SDK, which the Windows app uses, keeps its own license.
