OnionHop Preview for Windows (OnionHop-Preview-Setup-3.99.0.exe)

A preview of OnionHop 4. It is not finished: do not rely on it if your safety depends on it.

What it does to your computer
  It installs OnionHop as a program of its own with the name "OnionHop Preview". An OnionHop 3 stays as it is, with its
  settings, its shortcut and its place in the list of programs. The preview has settings of its own and takes nothing over
  from OnionHop 3 except a copy of your bridges and settings at its first start.
  Do not use both at the same time. Quit one with a right click on its icon beside the clock before you start the other.

What Windows says about this file
  The file is not signed, because this is a preview. So Windows does not know who made it, and it warns you:
  - Your browser may say that the file is not often downloaded. Choose to keep it.
  - A blue window says "Windows protected your PC". Click "More info", then "Run anyway".
  - Windows then asks whether an app from an unknown publisher may make changes. The setup needs that, because it puts
    the part of OnionHop that runs with administrator rights where no other program can change it.
  - If "Smart App Control" of Windows 11 is on, it blocks the file and there is no button to go on. Then wait for the signed
    version. Do not switch that protection off for this file.
  So look first whether the file is the right one. Open a terminal in the folder of the file and type
    certutil -hashfile OnionHop-Preview-Setup-3.99.0.exe SHA256
  The result has to be the number in the file with the ending .sha256.txt. Get that file from the same page as the setup.

How to remove it
  Windows settings, Apps, Installed apps, "OnionHop Preview", Uninstall. It disconnects first, lifts the block of the internet
  and switches off its Tor-only mode. Your settings and bridges stay, and it says where they are. The network driver Wintun
  stays in Windows too, because other VPN programs can use it.

If something goes wrong, tell us what you did and what you saw: https://github.com/center2055/OnionHop/issues
Never send bridge lines that somebody gave only to you.

--------------------------------------------------------------------------------------------------------------------------------

OnionHop Preview für Windows (OnionHop-Preview-Setup-3.99.0.exe)

Eine Vorschau auf OnionHop 4. Sie ist nicht fertig: Verlass dich nicht darauf, wenn deine Sicherheit davon abhängt.

Was sie mit deinem Computer macht
  Sie installiert OnionHop als eigenes Programm mit dem Namen "OnionHop Preview". Ein OnionHop 3 bleibt, wie es ist, mit seinen
  Einstellungen, seiner Verknüpfung und seinem Platz in der Liste der Programme. Die Vorschau hat eigene Einstellungen und
  übernimmt beim ersten Start nur eine Kopie deiner Brücken und Einstellungen aus OnionHop 3.
  Benutze nicht beide gleichzeitig. Beende das eine mit einem Rechtsklick auf sein Symbol neben der Uhr, bevor du das andere
  startest.

Was Windows zu dieser Datei sagt
  Die Datei ist nicht signiert, weil das eine Vorschau ist. Windows weiß also nicht, von wem sie kommt, und warnt dich:
  - Dein Browser sagt vielleicht, dass die Datei selten heruntergeladen wird. Wähl dort, dass du sie behalten willst.
  - Ein blaues Fenster sagt "Der Computer wurde durch Windows geschützt". Klick auf "Weitere Informationen" und dann auf
    "Trotzdem ausführen".
  - Danach fragt Windows, ob eine App von einem unbekannten Herausgeber Änderungen vornehmen darf. Das Setup braucht das, weil
    es den Teil von OnionHop, der mit Adminrechten läuft, dorthin legt, wo kein anderes Programm ihn ändern kann.
  - Wenn "Smart App Control" von Windows 11 an ist, sperrt es die Datei, und es gibt keinen Knopf zum Weitermachen. Warte dann
    auf die signierte Version. Schalte diesen Schutz nicht für diese Datei aus.
  Prüf deshalb zuerst, ob es die richtige Datei ist. Öffne ein Terminal im Ordner der Datei und tippe
    certutil -hashfile OnionHop-Preview-Setup-3.99.0.exe SHA256
  Das Ergebnis muss die Zahl in der Datei mit der Endung .sha256.txt sein. Hol sie von derselben Seite wie das Setup.

Wie du sie entfernst
  Windows-Einstellungen, Apps, Installierte Apps, "OnionHop Preview", Deinstallieren. Es trennt zuerst die Verbindung, hebt die
  Internetsperre auf und schaltet seinen Nur-Tor-Modus aus. Deine Einstellungen und Brücken bleiben, und es sagt, wo sie sind.
  Auch der Netzwerktreiber Wintun bleibt in Windows, weil andere VPN-Programme ihn benutzen können.

Wenn etwas schiefgeht, sag uns, was du getan und was du gesehen hast: https://github.com/center2055/OnionHop/issues
Schick nie Brückenzeilen mit, die jemand nur dir gegeben hat.
