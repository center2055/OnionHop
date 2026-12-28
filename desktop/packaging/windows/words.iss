; Everything that the setup says itself. The rest comes from Inno Setup.
[Messages]
#ifdef Preview
en.ReadyLabel1=Setup is ready to install [name]. It is not finished: do not rely on it if your safety depends on it.
de.ReadyLabel1=[name] kann jetzt installiert werden. Es ist noch nicht fertig: Verlass dich nicht darauf, wenn deine Sicherheit davon abhängt.
en.FinishedLabel=[name] is installed. It has its own folder and its own settings, and an OnionHop 3 on this computer stays as it is.%n%nDo not use both at the same time: quit one with a right click on its icon beside the clock before you start the other.
de.FinishedLabel=[name] ist installiert. Es hat einen eigenen Ordner und eigene Einstellungen, und ein OnionHop 3 auf diesem Computer bleibt, wie es ist.%n%nBenutze nicht beide gleichzeitig: Beende das eine mit einem Rechtsklick auf sein Symbol neben der Uhr, bevor du das andere startest.
en.UninstalledAll=%1 is removed.%n%nYour settings and bridges are still there. To delete them too, press Windows+R, type %%APPDATA%%, press Enter and delete the folder OnionHop-preview. Do the same with %%LOCALAPPDATA%%, where Tor has its files.%n%nThe network driver Wintun stays too, because other VPN programs can use it.
de.UninstalledAll=%1 ist entfernt.%n%nDeine Einstellungen und Brücken sind noch da. Um auch sie zu löschen, drück Windows+R, tippe %%APPDATA%%, drück die Eingabetaste und lösche den Ordner OnionHop-preview. Mach dasselbe mit %%LOCALAPPDATA%%, dort liegen die Dateien von Tor.%n%nAuch der Netzwerktreiber Wintun bleibt, weil andere VPN-Programme ihn benutzen können.
#else
en.UninstalledAll=%1 is removed.%n%nYour settings and bridges are still there, for the case that you install OnionHop again. To delete them too, press Windows+R, type %%APPDATA%%, press Enter and delete the folder OnionHop. Do the same with %%LOCALAPPDATA%%, where Tor has its files.%n%nThe network driver Wintun stays too, because other VPN programs can use it.
de.UninstalledAll=%1 ist entfernt.%n%nDeine Einstellungen und Brücken sind noch da, falls du OnionHop wieder installierst. Um auch sie zu löschen, drück Windows+R, tippe %%APPDATA%%, drück die Eingabetaste und lösche den Ordner OnionHop. Mach dasselbe mit %%LOCALAPPDATA%%, dort liegen die Dateien von Tor.%n%nAuch der Netzwerktreiber Wintun bleibt, weil andere VPN-Programme ihn benutzen können.
#endif

[CustomMessages]
en.StillOpen=%1 is still open and does not close. Quit it with a right click on its icon beside the clock, or restart the computer. Then try again.
de.StillOpen=%1 ist noch offen und schließt sich nicht. Beende es mit einem Rechtsklick auf sein Symbol neben der Uhr, oder starte den Computer neu. Versuch es dann noch einmal.
en.OtherTunnel=Another OnionHop on this computer is connected and uses the same tunnel program. Disconnect and quit it, then try again.
de.OtherTunnel=Ein anderes OnionHop auf diesem Computer ist verbunden und benutzt dasselbe Tunnelprogramm. Trenne und beende es, und versuch es dann noch einmal.
en.FilesStay=Another program holds files of %1, so they cannot be replaced. Restart the computer and start this setup again.
de.FilesStay=Ein anderes Programm hält Dateien von %1 fest, deshalb können sie nicht ersetzt werden. Starte den Computer neu und dann dieses Setup noch einmal.
en.TorOnlyStays=Tor-only mode could not be switched off. It lets only Tor use the internet, and without OnionHop you cannot switch it off any more.%n%nIf you choose No, OnionHop stays. Open it then and switch off Tor-only mode on the page Settings.%n%nRemove OnionHop anyway?
de.TorOnlyStays=Der Nur-Tor-Modus ließ sich nicht ausschalten. Er lässt nur Tor ins Internet, und ohne OnionHop kannst du ihn nicht mehr ausschalten.%n%nBei Nein bleibt OnionHop. Öffne es dann und schalte den Nur-Tor-Modus auf der Seite Einstellungen aus.%n%nOnionHop trotzdem entfernen?
en.LeftoversStay=Something of an earlier connection is still on this computer and could not be taken away. That can be the block of the internet, and without OnionHop you cannot lift it any more.%n%nIf you choose No, OnionHop stays. Open it then and press the button that Home shows.%n%nRemove OnionHop anyway?
de.LeftoversStay=Etwas von einer früheren Verbindung ist noch auf diesem Computer und ließ sich nicht entfernen. Das kann die Internetsperre sein, und ohne OnionHop kannst du sie nicht mehr aufheben.%n%nBei Nein bleibt OnionHop. Öffne es dann und drück den Knopf, den die Startseite zeigt.%n%nOnionHop trotzdem entfernen?
en.CoreStays=The folder %1 stays, because an OnionHop without a setup has files there too. If you do not use one any more, you can delete it.
de.CoreStays=Der Ordner %1 bleibt, weil auch ein OnionHop ohne Setup dort Dateien hat. Wenn du keines mehr benutzt, kannst du ihn löschen.
#ifdef Preview
en.OldTorOnly=Tor-only mode is on, and OnionHop 3 has switched it on. It stays on, so only Tor can use the internet. You can switch it off in the settings of OnionHop 3.
de.OldTorOnly=Der Nur-Tor-Modus ist an, und OnionHop 3 hat ihn eingeschaltet. Er bleibt an, also kommt nur Tor ins Internet. Ausschalten kannst du ihn in den Einstellungen von OnionHop 3.
#else
en.OtherUser=You are signed in as %1, but Windows runs this setup as %2. OnionHop belongs to one user, so it would be installed for the wrong one.%n%nSign in as an administrator, or use the portable version, which needs no setup.
de.OtherUser=Du bist als %1 angemeldet, aber Windows führt dieses Setup als %2 aus. OnionHop gehört zu einem Benutzer und würde für den falschen installiert.%n%nMelde dich als Administrator an, oder nimm die portable Version, die kein Setup braucht.
en.NotYet=This OnionHop 3 uses something that OnionHop 4 cannot do yet:%n%n%1%nIf you go on, that ends. Your files stay, and you can install OnionHop 3 again.%n%nReplace OnionHop 3 anyway?
de.NotYet=Dieses OnionHop 3 benutzt etwas, das OnionHop 4 noch nicht kann:%n%n%1%nWenn du weitermachst, endet das. Deine Dateien bleiben, und du kannst OnionHop 3 wieder installieren.%n%nOnionHop 3 trotzdem ersetzen?
en.OnionServices=Onion services that you run
de.OnionServices=Onion-Dienste, die du betreibst
en.Volunteering=Helping others as a Snowflake proxy
de.Volunteering=Anderen als Snowflake-Proxy helfen
en.Dnstt=dnstt bridges
de.Dnstt=dnstt-Brücken
en.TaskStays=OnionHop 3 has a task that starts it with administrator rights when you sign in, and Windows does not remove it. Restart the computer and start this setup again.
de.TaskStays=OnionHop 3 hat eine Aufgabe, die es beim Anmelden mit Adminrechten startet, und Windows entfernt sie nicht. Starte den Computer neu und dann dieses Setup noch einmal.
#endif
