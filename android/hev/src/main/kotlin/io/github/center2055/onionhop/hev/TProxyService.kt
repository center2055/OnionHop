package io.github.center2055.onionhop.hev

/**
 * JNI entry points of hev-socks5-tunnel. The library registers these exact names on this exact class.
 * There is one tunnel per process.
 */
object TProxyService {
    init {
        System.loadLibrary("hev-socks5-tunnel")
    }

    /** Starts the tunnel thread. Returns true before the config was read: check [TProxyIsRunning] shortly after. */
    @JvmStatic external fun TProxyStartService(configPath: String, fd: Int): Boolean

    /** Blocks until the tunnel has ended. Never on the main thread, and never close the fd before it returned. */
    @JvmStatic external fun TProxyStopService(): Boolean

    @JvmStatic external fun TProxyIsRunning(): Boolean

    /** tx packets, tx bytes, rx packets, rx bytes; tx is what apps sent. */
    @JvmStatic external fun TProxyGetStats(): LongArray

    /**
     * Whether the tunnel answers questions for names. While it does not, they get an error that means "try later". The
     * choice also counts for tunnels that start later, and may be made at any time.
     */
    @JvmStatic external fun TProxyAnswerNames(on: Boolean)
}
