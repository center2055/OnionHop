OnionHop 4, a preview with the window (version 3.99.0), for Windows

What works
  Home, Bridges, Relays, Settings, Logs and About, with the real Tor.
  "Only your browser": programs that use the proxy of Windows go through Tor, all others do not.
  "Whole computer": the other programs go through Tor too. Windows asks for administrator rights for it. This version cannot
  block the internet yet, so first switch off "Block the internet if Tor drops" on Home. Without the block a program can go
  online without Tor for a moment, for example when the connection drops.
  The internet block and the page Apps come later.
  It is not finished. Do not rely on it if your safety depends on it.

How to start it
  Disconnect and quit OnionHop 3 first, because both use the proxy of Windows.
  Unpack the whole archive into a folder of your own and start OnionHopV3.exe. Nothing has to be installed. The programs are
  not signed yet, so Windows may warn you: "More info", then "Run anyway".
  To see that it works, connect and open https://check.torproject.org in your browser.

How to remove it
  Press Disconnect, quit OnionHop with a right click on its icon beside the clock, and delete the folder. Then press Windows+R,
  type %APPDATA%, press Enter and delete the folder OnionHop-preview. Do the same with %LOCALAPPDATA%.
  If you have used "Whole computer", type %ProgramFiles% in the same way, open the folder OnionHop and delete the folders
  "core" and "helper" in it.
  An OnionHop 3 on this computer and its settings are not touched.

If you have no internet after a crash, start OnionHop again. It puts Windows back as it was. If it shows "Repair", press that.

The folder "licences" has the licences of the programs in this archive. The source of OnionHop is at
https://github.com/center2055/OnionHop
