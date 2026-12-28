# Helper on Windows: checklist for a volunteer

GitHub tries the helper with every other case (`desktop-helper.yml` and `desktop-tunnel-real.yml`). It cannot click on the
question of Windows for administrator rights, and it cannot restart a computer or shut it down. That needs a person with a
real computer and about 40 minutes, and 20 more for the setup.

"Turn on the tunnel" means: choose "Whole computer" on the first page, leave "Block the internet if Tor drops" on, and
connect. "Turn it off" is "Disconnect". On the command line it is `connect --mode tun` and `disconnect`, after a start of
`OnionHopV3.Cli.exe` without anything behind it, in a normal window and not as an administrator. "Close OnionHop" is `quit`
there.

## Before you start

- Windows 10 22H2 or Windows 11, with all updates. A virtual machine is fine.
- Close other VPN programs, and OnionHop 3 if you have it.
- Write down the version of Windows (`winver`) and of OnionHop, and whether you used the setup or the portable version.
- For part 3 you need a second account that is an administrator, while you are signed in with a normal one.

"Block the internet if Tor drops" does what it says: after a crash nothing gets out until you lift it. If the internet does
not work after one of the steps:

1. Start OnionHop again. If it says "The internet is blocked", press "Restore internet". On the command line it is
   `OnionHopV3.Cli.exe disconnect`. Windows asks for the rights once.
2. If "Tor-only mode" is on, switch it off: `OnionHopV3.Cli.exe tor-only off`.
3. If that does not help, choose "Restart" in the start menu, not "Shut down".

Please report it if a line of the lists below did not lead you to expect it, and always if step 1 or 2 did not help.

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
| End OnionHop in the Task Manager | After five seconds `OnionHopHelper.exe` and `sing-box.exe` are gone. Pages do not load, because the block stays. |
| Start OnionHop again | It says "The internet is blocked" and has the button "Restore internet". It has not asked for rights yet. |
| Press the button and type the password | Pages load again as without OnionHop. |
| Turn on the tunnel and close the question without a password | The same as in part 2. |

## 4. The computer sleeps

| Do | Should happen |
| --- | --- |
| Tunnel on, let the computer sleep for a minute, wake it up | Pages load again within half a minute, or OnionHop says what is wrong. |
| The same, and close the lid or choose "Sleep" for an hour | The same. |

## 5. Restart and shut down

Nobody has seen this part yet. Please do all of it once on Windows 10 and once on Windows 11, and write down for every line
what you saw, also if it was right.

First look whether the fast start is on: Control Panel, Power Options, "Choose what the power buttons do". The line is "Turn on
fast startup". If the line is missing, the computer has no fast start: please write that down. "Shut down" in this list always
means the command in the start menu with the fast start on. With it Windows keeps a part of its memory, so a block may still
be there afterwards. That is no mistake if OnionHop finds it and lifts it.

| Do | Should happen |
| --- | --- |
| Tunnel on, "Restart" without closing OnionHop. Do not start OnionHop yet | Pages load without OnionHop. |
| Then start OnionHop | It does not say that the internet is blocked. Connect and disconnect work. |
| Tunnel on, "Shut down" without closing OnionHop, switch on again. Do not start OnionHop yet | Write down whether pages load. |
| Then start OnionHop | If pages did not load, it says "The internet is blocked", and "Restore internet" brings them back. If they did, it says nothing of a block. |
| Tunnel on, end OnionHop in the Task Manager, so that only the block is left, then "Restart" | Pages load without OnionHop. |
| The same with "Shut down" and switching on again | As three lines above. |
| Tunnel on, hold the power button until the computer is off, switch on again | Pages load without OnionHop, or OnionHop finds the block. |
| Tor-only mode on, "Restart". Do not start OnionHop yet | Pages do not load, because this mode stays on. |
| Then start OnionHop and connect with "Only your browser" | The browser works through Tor. |
| `OnionHopV3.Cli.exe tor-only off` | Pages load without OnionHop. |
| Tor-only mode on, "Shut down", switch on again, `tor-only off` | The same. |

To see what is left of a block, open PowerShell as an administrator and send us what these two lines say. They change nothing:

```
netsh wfp show filters file=- | Select-String OnionHop
Get-NetRoute -InterfaceIndex 1 | Where-Object DestinationPrefix -like '*/1'
```

## 6. Linux inside Windows

Only for somebody who has WSL 2 already. On GitHub it worked in some runs, and in others the whole test machine went silent.
It also happened once without any part of OnionHop, but nobody knows yet whether that was the reason each time. So please
save your work first.

| Do | Should happen |
| --- | --- |
| Start Linux, then turn on the tunnel, and open a page in Linux | It loads, and check.torproject.org says that it comes through Tor. |
| Leave both on for half an hour and use the computer | Windows stays usable, and pages load in Windows and in Linux. |
| Turn off the tunnel | Pages load in both without Tor. |

If the computer stops answering or loses the internet, write down when that was and what you had done just before.

## 7. A computer without IPv6

Only for somebody who has switched IPv6 off in Windows (the value `DisabledComponents`) or wants to do it for this test. It
needs a restart, so GitHub cannot try it.

| Do | Should happen |
| --- | --- |
| Turn on the tunnel | It is on. OnionHop may say that IPv6 is missing in the tunnel. |
| Open a page | It loads. |
| End `sing-box.exe` in the Task Manager | Pages come back after some seconds, and OnionHop is connected again. |
| Turn off the tunnel | Pages load as before. |

## 8. The setup

GitHub tries the setup without anybody at the computer and without a browser. So these lines need a person.

| Do | Should happen |
| --- | --- |
| Download the setup with a browser and start it | Windows says that it protected your PC. "More info" shows "Unknown publisher" and "Run anyway". Please write down when it says something else, or if the browser removes the file. |
| Look whether Smart App Control is on: Windows Security, "App & browser control". If it is on, start the setup | Windows blocks it, and there is no button to go on. Please leave Smart App Control on. |
| Go on. Windows asks for administrator rights | The question says "Unknown publisher". |
| Install the preview while your own OnionHop 3 is there, then use OnionHop 3 again | It starts with your settings and bridges, as before. |
| Quit OnionHop 3 and start the preview | It has your bridges, and it connects. |
| Remove the preview in the settings of Windows, also while it is connected | It asks for the rights, then nothing of it is in the list of programs. Pages load. |

Only for the setup of version 4, with an OnionHop 3.13 that you really use:

| Do | Should happen |
| --- | --- |
| Start the setup while OnionHop 3 is connected | OnionHop 3 closes, and OnionHop 4 is there once, with your settings and bridges. |
| Restart the computer | Windows starts no old OnionHop, and no question for rights comes by itself. |
| Sign in with a normal account, start the setup and type the password of an administrator | It stops with a sentence that names both accounts, and nothing is installed. |

## What to send

For every line that went differently: what you saw, the text of the message, and the time. Please leave out your name,
the name of your computer and your addresses.
