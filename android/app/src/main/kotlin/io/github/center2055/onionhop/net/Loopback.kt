package io.github.center2055.onionhop.net

import java.net.InetAddress

/** Where Tor and the bridge helper listen. Android's own getLoopbackAddress() is ::1, and nobody answers there. */
val LOOPBACK: InetAddress = InetAddress.getByAddress(byteArrayOf(127, 0, 0, 1))
