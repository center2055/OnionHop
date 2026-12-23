# hev-socks5-tunnel

The engine that takes traffic from Android's VPN interface and hands it to Tor's SOCKS port.

`src/main/jni/hev-socks5-tunnel` is [hev-socks5-tunnel](https://github.com/heiher/hev-socks5-tunnel) 2.21.0
(`74a76b9eca60f34b72f333f8664d353a0c9adf20`, MIT) with its submodules at the commits it pins: hev-socks5-core
`d9c3901`, hev-task-system `9d9ecae`, lwIP `8115cd6`, yaml `0c82efd`. Left out: tests, benchmarks, docker, wintun.

The files in `patches/` are already applied, in order:

1. Upstream `504b66fa`: the last data of a connection is still sent after both sides closed.
2. `udp: 'reject'`: UDP opens no proxy session, because Tor carries none. TCP to the DNS address or to a mapped
   address without a name is reset instead of being sent to Tor.
3. Rejected UDP is answered with ICMP "port unreachable", so QUIC falls back to TCP at once.
4. The app can switch the answers to name questions off and on, also while no tunnel runs. While they are off, every
   question gets the error SERVFAIL. No address is given out that Tor could not serve yet.
