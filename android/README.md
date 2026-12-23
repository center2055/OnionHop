# OnionHop for Android

A native app (Kotlin, Jetpack Compose, Android 8 and newer) that sends the traffic of a phone, or of some apps, through Tor.

## What is where

| Folder | Content |
|---|---|
| `core/` | Decisions without Android: Smart Connect, bridge lines, Tor's control protocol, hiding addresses in logs |
| `app/` | The app: user interface, VPN service, running Tor and lyrebird, settings |
| `hev/` | The tunnel engine between the VPN interface and Tor's SOCKS port, see [hev/README.md](hev/README.md) |
| `probe/` | A second app, only for tests: it tells whether other apps on the phone really use Tor |
| `scripts/` | Fetch Tor, renew the bridges that come with the app |
| `ci/` | What GitHub Actions runs, see `.github/workflows/android.yml` |

## Build and test

You need JDK 21 or newer and the Android SDK (`ANDROID_HOME`) with `platforms;android-37.1`, `build-tools;37.0.0` and
`ndk;30.0.16248370`. On Windows, run the scripts in Git Bash. In this folder:

```
./scripts/fetch-tor.sh                             # once, and after every new Tor version
./gradlew :app:assembleDebug                       # APKs in app/build/outputs/apk/debug
./gradlew :core:test :app:testDebugUnitTest :app:lintDebug
```

| Build | App id ends with | For |
|---|---|---|
| `assembleDebug` | `.debug` | Development. Writes its log to logcat too |
| `assemblePreview` | `.test` | Testers: the same code and shrinking as a release, signed with the public test key |
| `assembleRelease` | nothing added | Users |

Every push to the branch `android` builds the app and tests it on emulators with several versions of Android:

- `ci/emulator-test.sh` runs the instrumented tests of the debug build, then the scripts below.
- `ci/preview-test.sh` connects and disconnects with the shrunk build.
- `ci/rough-test.sh` takes the network away, updates and kills the app, and watches for traffic that gets around Tor.
- `ci/censored-test.sh` blocks all public Tor relays and checks that the app gets through with a bridge.
- `ci/private-dns-test.sh` sets Private DNS to a fixed server and checks that websites load as soon as the app says
  "Connected", and that it says what is wrong if the server cannot be reached.
- `ci/check-native.sh` compares Tor and lyrebird inside the finished APKs with the checked files.

These scripts change settings of the device and end apps. Use them with an emulator, not with your own phone.
Their output is public, so it must never contain addresses, bridges or host names.

## The icons that hide the app

People can give the app another icon and name. Every look is an `activity-alias` in the manifest and an entry in
`look/AppLook.kt`, and Android remembers which one is on. So:

- Never remove or rename an alias. Whoever uses it would lose the app from the home screen with the update.
- `.MainActivity` is the alias with OnionHop's own icon. It has the name of the activity in the first betas, so their
  icons still work. The activity itself is `.AppActivity` and has no icon.
- Never turn an alias off while the app is on the screen. From Android 10 on, the system closes an app about a second after
  the name it was opened with is gone. `ChangeLookOnScreenTest` checks that.
- Nothing that we show to others may say OnionHop or Tor while the app is hidden: notification, start screen, recent
  apps, our own lock screen.
- Some places take the name from the manifest whatever we do: the list of apps, the VPN settings, the Quick Settings panel
  while a VPN is on, and from Android 15 on the question for a fingerprint or a face. The screen "Hide OnionHop" has to
  name them all. Because of the last one, a hidden app asks there only after a tap on "Unlock".

## Where Tor and the bridges come from

- **Tor, lyrebird and GeoIP** come from the Tor Project's expert bundles for Android and are not in this repository.
  `scripts/fetch-tor.sh` names the version and the SHA-256 of every bundle and program, and also checks the signature
  of the Tor Browser developers. For a new version, change the version and the hashes there.
- **Bridges** for the first connection come with the app. The [README](app/src/main/assets/bridges/README.md) beside
  them names every source and how to renew it. A unit test checks each line with the rules of the app. Later the app
  fetches newer ones through Tor.

## Signing a release

Only the owner of OnionHop has the release key. It never belongs in this repository, in an issue or in a log. If it is
lost, nobody who has the app can update it, so it needs a backup.

1. Raise `appVersionName` and `appVersionCode` in `app/build.gradle.kts`, or phones refuse the update.
2. Write [release-notes.md](release-notes.md). Its first line names the version and becomes the title.
3. Renew the bridges with `python -I scripts/snapshot-bridges.py`, and get all of it to `master`.
4. Start **Release Android** under Actions on `master` with a new tag. It builds and tests the app, then waits.
5. The owner approves. GitHub signs the APKs, publishes them and changes `latest.json`.

Without a tag, the same workflow only signs. The key and its password are secrets of the environment `android-release`
(Settings > Environments), which works only on `master` and only with the owner's approval. If GitHub is not available,
the owner can sign on their own PC with [scripts/sign-release.ps1](scripts/sign-release.ps1).

**The tag must be `android-` and a running number**, such as `android-2`, and the release must never become the
"latest" one. The desktop app reads the releases of the same repository: a tag with a dot in its number, such as
`android-3.13.0`, looks like an update of the desktop app to people who chose its preview channel. The number of the
version belongs in the title. Neither the tag nor the title may contain "beta", "alpha" or "rc": the history in the
desktop app up to 3.12.2 leaves out every release before the first one with such a word. So `3.13.0-beta.2` has the title
"OnionHop for Android 3.13.0 Preview 2".

A store that updates its apps itself needs `-PforStore`. That build never asks for new versions.

`ci/test-key.keystore` is public on purpose. It only lets test builds update each other and must never sign a release.

## Telling people about a new version

Most people install the APK by hand, so the app itself has to tell them about an update. Once a day while connected, it
reads [latest.json](latest.json) from the branch `master` through Tor. If the `versionCode` there is higher than its own,
Home shows the `versionName` and opens the download page on a tap. It never downloads or installs anything.

**`latest.json` on `master` has to change with every release**, but only after the APKs are on the download page. The
release workflow does both. By hand, take the values from `app/build.gradle.kts`. The name may have at most 20 characters: digits, dots, letters from A to Z and minus.
Up to 14 characters, such as `3.13.0-beta.12`, fit on one line of a small phone.
While the file is missing or damaged, nobody hears of the update. A unit test checks that the app can read it.

If GitHub does not send the file, the app asks for it at `center2055.github.io/OnionHop`. That address only works while
GitHub Pages is turned on for this repository, with the branch `master` as its source.
