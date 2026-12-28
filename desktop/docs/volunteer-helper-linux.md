# Helper on Linux: checklist for a volunteer

GitHub tries the tunnel and the block on five Linux systems (`.github/workflows/desktop-tunnel-linux.yml`). Nobody can type
a password there. That needs a person with a real desktop, GNOME or KDE, and about 20 minutes.

Use the command line for it: `./OnionHopV3.Cli` in the unpacked archive, without anything behind it and without sudo. "Turn
on the tunnel" is then `connect --mode tun`, "turn it off" is `disconnect`, and "close OnionHop" is `quit`. "Block" means
that nothing leaves the computer without Tor.

## Before you start

- Close other VPN programs, and OnionHop 3 if you have it.
- Write down the name and version of the system (`cat /etc/os-release`), the desktop, whether it runs with Wayland or X11
  (`echo $XDG_SESSION_TYPE`), and whether you use the AppImage, an archive or a package.
- Leave your firewall as it is, but write down which one it is (ufw, firewalld or none).

If the internet does not work after one of the steps, start OnionHop again and turn off the tunnel. If that does not help,
restart the computer. Please report it in both cases, because it must not happen.

## 1. You type the password

| Do | Should happen |
| --- | --- |
| Turn on the tunnel | The window of your desktop asks for a password, once. Write down what it says. |
| Type it | The tunnel is on after some seconds. https://check.torproject.org says that you use Tor. |
| Turn it off, then on again | Nobody asks again while OnionHop stays open. |
| Close OnionHop | The internet works as before. `pgrep -l 'OnionHop|sing-box'` shows nothing. |

## 2. You do not

| Do | Should happen |
| --- | --- |
| Turn on the tunnel and close the window for the password | OnionHop says that you declined, and does not ask again by itself. |
| Type a wrong password until the window goes away | The same. |
| Leave the window open for two minutes, then type the password | The tunnel comes up all the same. |

## 3. Something ends too early

| Do | Should happen |
| --- | --- |
| Tunnel on, then `pkill -9 OnionHopV3.Cli` in another terminal | After 5 seconds `ip link show OnionHop` finds nothing. No page loads, because the block stays. |
| Start OnionHop again and turn off the tunnel | It asks for the password. Then the internet works as before. |
| Tunnel on, let the computer sleep for a minute, wake it up | Pages load again within half a minute, or OnionHop says what is wrong. |
| Tunnel on, change from Wi-Fi to a cable or to a phone | The same. |
| Tunnel on, restart the computer without closing OnionHop | The internet works before OnionHop is started. |

## 4. Only on Fedora and openSUSE

| Do | Should happen |
| --- | --- |
| `getenforce` | It says "Enforcing". Then do part 1 again and look for a message of SELinux. |

## What to send

For every line that went differently: what you saw, the text of the message, and the time. Please leave out your name, the
name of your computer and your addresses.
