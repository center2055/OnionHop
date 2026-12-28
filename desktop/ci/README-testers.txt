OnionHop 4, a preview for testers (version 3.99.0)

What this is
  The command line of the next OnionHop. It connects you with the Tor network, and if your network blocks Tor it looks for
  a bridge by itself. There is no window yet. Only programs that use the proxy go through Tor. On Linux it can
  also lead the whole computer through Tor, see below. It is not finished. Do not rely on it if your safety depends on it.
  Your provider can see that you use Tor, or that you contact servers that are known as bridges. If that is dangerous where
  you are, do not take part in this test.

How to start it
  Unpack the whole archive into a folder of your own. Nothing has to be installed, and no administrator is needed.
  Windows: open the folder and start OnionHopV3.Cli.exe. The program is not signed yet, so Windows may warn you. Type
           connect and press Enter.
  Linux:   open a terminal in the folder and type  ./OnionHopV3.Cli  and then  connect
  It says what it tries. That can take a few minutes. "Connected via ..." means that it worked. On a computer with a desktop
  your browser then goes through Tor. To see that, open https://check.torproject.org
  Type  disconnect  to end the connection and  quit  to leave. The proxy of your computer is then as it was before.
  Linux only, for the whole computer: type  connect --mode tun  instead. A desktop asks for the password of an administrator
  then. Without a desktop start it with sudo. Until you type  disconnect  nothing gets out past Tor, also while Tor is away.
  Type  help  to see what else it can do. The help calls the program "onionhop". Here that is OnionHopV3.Cli.exe or
  ./OnionHopV3.Cli  On Windows it also names the tunnel, --mode tun, and tor-only. Those need programs that are not in this
  archive.
  If the program or the computer was ended by force, your browser may have no connection. Then start the program again and
  type  disconnect

What to send back
  - The line that begins with "Connected via" or "Not connected", and the lines before it that begin with "[" or say
    "did not work". The IP in the line "Connected via" belongs to Tor and not to you.
  - The country you are in, and if you like the kind of network: home, mobile, school, work.
  Never send your own address, and no bridge that somebody has given to you.
  Send it to the person who gave you this archive.

How to remove it
  Type  disconnect  and  quit , then delete the folder. It also keeps settings and the programs for Tor in your user folder.
  Delete these two as well:
  Windows: OnionHop-preview in %APPDATA% and OnionHop-preview in %LOCALAPPDATA%
           (press Windows+R, type one of the two names with the % and press Enter)
  Linux:   ~/.config/OnionHop-preview and ~/.local/share/OnionHop-preview
           After a tunnel also /var/lib/onionhop, with: sudo rm -r /var/lib/onionhop
  Where the proxy of the system was set, a small file system-proxy-before.txt is left in a folder named OnionHop, in
  %LOCALAPPDATA% or ~/.local/share. An OnionHop 3 uses that folder too. So if you have one, delete only this file, else the
  whole folder. The settings of an OnionHop 3 are not touched.

The folder "licences" has the licences of all programs in this archive. The source of OnionHop is at
https://github.com/center2055/OnionHop
