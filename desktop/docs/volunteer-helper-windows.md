# Helper on Windows: checklist for a volunteer

GitHub tries the helper with every other case (`.github/workflows/desktop-helper.yml`). It cannot click on the question
of Windows for administrator rights. That needs a person with a real computer and about 20 minutes.

Until the window has a button for the tunnel, use the command line. Start `OnionHopV3.Cli.exe` without anything behind it,
in a normal window and not as an administrator. "Turn on the tunnel" is then `connect --mode tun`, "turn it off" is
`disconnect`, and "close OnionHop" is `quit`.

## Before you start

- Windows 10 22H2 or Windows 11, with all updates. A virtual machine is fine.
- Close other VPN programs, and OnionHop 3 if you have it.
- Write down the version of Windows (`winver`) and of OnionHop, and whether you used the setup or the portable version.
- For part 3 you need a second account that is an administrator, while you are signed in with a normal one.

If the internet does not work after one of the steps, close OnionHop and start it again. If that does not help, restart
the computer. Please report it in both cases, because it must not happen.

## 1. You say yes

| Do | Should happen |
| --- | --- |
| Turn on the tunnel | Windows asks once, and the question names OnionHop. |
| Choose "Yes" | No black window appears, also not for a moment. The tunnel is on after a few seconds. |
| Open a page | It loads. |
| Turn off the tunnel, then on again | Windows does not ask again while OnionHop stays open. |
| Close OnionHop | The internet works as before. No `OnionHopHelper.exe` and no `sing-box.exe` is left in the Task Manager. |

## 2. You say no

| Do | Should happen |
| --- | --- |
| Turn on the tunnel and choose "No" | OnionHop says that you declined. It does not show another error and does not ask again by itself. |
| Turn on the tunnel again | Windows asks again. "Yes" works. |
| Turn on the tunnel and leave the question open for one minute, then choose "Yes" | The tunnel comes up all the same. |
| Turn on the tunnel and leave the question open until Windows takes it away (after some minutes) | The same as after "No". Please write down what OnionHop says. |
| Turn on the tunnel, leave the question open and cancel in OnionHop | OnionHop is ready again at once. A "Yes" that comes afterwards starts no tunnel. |

## 3. Another account is the administrator

Sign in with a normal account. Windows then asks for the password of the administrator.

| Do | Should happen |
| --- | --- |
| Turn on the tunnel and type the password | The tunnel is on, as in part 1. |
| End OnionHop in the Task Manager | After five seconds the internet works as before, and both programs are gone. |
| Turn on the tunnel and close the question without a password | The same as in part 2. |

## 4. The computer sleeps or is switched off

| Do | Should happen |
| --- | --- |
| Tunnel on, let the computer sleep for a minute, wake it up | Pages load again within half a minute, or OnionHop says what is wrong. |
| Tunnel on, restart Windows without closing OnionHop | After the restart the internet works before OnionHop is started. |
| Tunnel on, shut down and start again (Windows then uses its fast start) | The same. |

## What to send

For every line that went differently: what you saw, the text of the message, and the time. Please leave out your name,
the name of your computer and your addresses.
