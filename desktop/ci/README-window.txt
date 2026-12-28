OnionHop 4, a preview with the window (version 3.99.0), for Windows

What works
  Home, Bridges, Relays, Settings, Logs and About, with the real Tor.
  "Only your browser": programs that use the proxy of Windows go through Tor, all others do not.
  "Whole computer": the other programs go through Tor too. Windows asks for administrator rights for it.
  "Block the internet if Tor drops" is on for that at first. Then nothing gets out past Tor while OnionHop connects and while
  Tor is away. "Disconnect" ends the block. After a connection that failed or a crash the internet stays blocked until you
  press "Restore internet" on Home. If you switch the block off, a program can go online without Tor for a moment, for example
  when the connection drops.
  "Tor-only mode" on the page Settings is off at first. It lets only Tor out, also while OnionHop is closed and after a restart
  of Windows, until you switch it off there.
  The page Apps comes later, so "Some apps" on Home has nothing to choose from yet.
  It is not finished. Do not rely on it if your safety depends on it.

How to start it
  Disconnect and quit OnionHop 3 first, because both use the proxy of Windows.
  Unpack the whole archive into a folder of your own and start OnionHopV3.exe. Nothing has to be installed. The programs are
  not signed yet, so Windows may warn you: "More info", then "Run anyway".
  To see that it works, connect and open https://check.torproject.org in your browser.

How to remove it
  Press Disconnect. If Home then says that the internet is blocked, press "Restore internet". Switch off "Tor-only mode" on the
  page Settings if it is on. Without OnionHop nothing is left that could do these two for you.
  Quit OnionHop with a right click on its icon beside the clock, and delete the folder. Then press Windows+R, type %APPDATA%,
  press Enter and delete the folder OnionHop-preview. Do the same with %LOCALAPPDATA%.
  If you have used "Whole computer", type %ProgramFiles% in the same way, open the folder OnionHop and delete the folders
  "core" and "helper" in it.
  An OnionHop 3 on this computer and its settings are not touched.

If you have no internet, start OnionHop again. If it says that the internet is blocked, press "Restore internet". If it shows
"Repair", press that. If it shows the button "Tor-only mode", press that and switch the mode off. If nothing of that helps,
choose "Restart" in the start menu, not "Shut down".

The folder "licences" has the licences of the programs in this archive. The source of OnionHop is at
https://github.com/center2055/OnionHop
