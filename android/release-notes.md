# OnionHop for Android 3.13.0 Preview 3

The third public beta of OnionHop for Android. It is a native app of its own, not a copy of the desktop app: it sends the traffic of your phone, or only of the apps you choose, through Tor.

**This is a beta.** It is tested automatically on Android 8, 13, 15 and 16 and by hand in an emulator. So far only a few people have used it on real phones, it was never tested in a country that blocks Tor, and nobody outside the project has checked it. Please do not rely on it where being found out would put you in danger. If something does not work, please [open an issue](https://github.com/center2055/OnionHop/issues) and name your phone and Android version.

### New in this beta

- **Use a single one of your bridges.** In "Your bridges" you now tap the bridge you want, or "All of them". A bar on the same screen connects and shows how far it is.
- **Switch right away.** If a bridge hangs or does not get through, tap another one and OnionHop tries that one at once. A connection that works is only ended when you say so.
- **Your bridges come first.** The list is now at the top, with a pencil to change or delete each bridge, and the field for new ones is below it.
- **See your traffic.** While connected, the start screen shows how fast your apps receive and send, and how much it was so far.
- **Telegram, Discord and Ko-fi** are now linked under About.
- **Fixed:** "Undo" after deleting a bridge keeps bridges that you added since.

Thank you to everybody who tried the last beta and wrote to us. You can install this version over the old one, and your settings stay.

### What it can do

- **One tap to connect.** Smart Connect finds a way that works on your network, directly or through bridges, and starts with what fits your country.
- **Bridges for censored networks:** obfs4, WebTunnel, Snowflake and meek come with the app. You can also paste your own or get some from Tor's bot on Telegram.
- **All apps or only some.** You choose which apps use Tor.
- **Block internet while connecting**, so that nothing goes out before Tor is ready.
- **Choose the exit country**, and get a new identity with one tap.
- **Hide OnionHop** behind another icon and name, if you like with your screen lock in front of it. That helps against a glance: Android itself still shows the name OnionHop, for example in its list of apps.
- **Nine languages:** English, Arabic, Chinese, French, German, Persian, Russian, Spanish and Turkish. Corrections by native speakers are welcome.
- No account, no ads, no tracking.

### Good to know

- Tor carries no UDP, so calls and some games do not work in apps that use Tor.
- Anonymity also depends on your browser. For that, Tor Browser is the better choice.
- Android allows only one VPN at a time.

### Which file?

| File | For |
| :--- | :--- |
| `OnionHop-Android-3.13.0-beta.3-arm64-v8a.apk` | Nearly every phone from the last years |
| `OnionHop-Android-3.13.0-beta.3-armeabi-v7a.apk` | Older phones with 32 bits |
| `OnionHop-Android-3.13.0-beta.3-x86_64.apk` | Emulators and some Chromebooks |
| `OnionHop-Android-3.13.0-beta.3-universal.apk` | If you are not sure. Works on all of them, but is bigger |

Android asks once whether your browser may install apps. OnionHop tells you on its start screen when there is a new version.

`SHA256SUMS.txt` has the checksums. All files are signed with the same key. SHA-256 of its certificate:

`3c418dbb6493eac459de44997c14d7d0ae25fa947d72e77797fb16666aadf01a`

The Windows, macOS and Linux versions are in the [latest desktop release](https://github.com/center2055/OnionHop/releases/latest).
