#!/bin/bash
set -e

# Usage: bash download-deps.sh [x64|arm64|arm]
#
# x64 bundles the Tor Project's expert bundle. The Tor Project publishes no Linux ARM expert bundle in
# its stable channel, so arm64 and arm (32-bit ARMv7, e.g. a Raspberry Pi on 32-bit Raspberry Pi OS)
# build Tor and the transports from source instead (#89). That works from an x86_64 host with the
# cross compiler (gcc-aarch64-linux-gnu or gcc-arm-linux-gnueabihf), or natively on the ARM machine.
# Without an argument the architecture of this machine is used.
if [ -n "$1" ]; then
    TARGET_ARCH="$1"
else
    case "$(uname -m)" in
        aarch64|arm64) TARGET_ARCH="arm64" ;;
        armv7l|armv8l|armhf) TARGET_ARCH="arm" ;;
        *) TARGET_ARCH="x64" ;;
    esac
fi

case "$TARGET_ARCH" in
    x64|amd64|x86_64)
        TARGET_ARCH="x64"; GO_ARCH="amd64"; GO_ARM=""; CROSS=""; RUST_TARGET=""
        SING_BOX_ARCH="amd64"; XRAY_ARCH="64" ;;
    arm64|aarch64)
        TARGET_ARCH="arm64"; GO_ARCH="arm64"; GO_ARM=""; CROSS="aarch64-linux-gnu"; RUST_TARGET="aarch64-unknown-linux-gnu"
        OPENSSL_TARGET="linux-aarch64"; DEB_ARCH="arm64"; SING_BOX_ARCH="arm64"; XRAY_ARCH="arm64-v8a" ;;
    arm|armv7|armhf)
        TARGET_ARCH="arm"; GO_ARCH="arm"; GO_ARM="7"; CROSS="arm-linux-gnueabihf"; RUST_TARGET="armv7-unknown-linux-gnueabihf"
        OPENSSL_TARGET="linux-armv4"; DEB_ARCH="armhf"; SING_BOX_ARCH="armv7"; XRAY_ARCH="arm32-v7a" ;;
    *)
        echo "Unknown architecture '$TARGET_ARCH'. Use x64, arm64 or arm."
        exit 1 ;;
esac

if [ -n "$CROSS" ]; then
    if ! command -v "$CROSS-gcc" >/dev/null 2>&1; then
        echo "Building for $TARGET_ARCH needs $CROSS-gcc (Debian/Ubuntu: apt install gcc-$CROSS libc6-dev-$DEB_ARCH-cross make perl)."
        exit 1
    fi
    if ! command -v go >/dev/null 2>&1; then
        echo "Building for $TARGET_ARCH needs Go: lyrebird and conjure are built from source."
        exit 1
    fi
fi

REPO_ROOT="$(pwd)"
TOR_DIR="$REPO_ROOT/OnionHop/tor"
VPN_DIR="$REPO_ROOT/OnionHop/vpn"
ARTI_HOP_DIR="$REPO_ROOT/OnionHop/artihop"
SNOWFLAKE_DIR="$REPO_ROOT/OnionHop/snowflake"
PT_DIR="$TOR_DIR/pluggable_transports"
TEMP_DIR="$REPO_ROOT/temp_deps_linux"

# Versions
# Tor Browser's expert bundle, the same release on every platform: 16.0.3 ships tor 0.4.9.17 and
# lyrebird 0.10.0. A Tor Browser version says nothing about the tor inside it (15.0.14 still had 0.4.9.8),
# so check the bundle's tor --version when moving this.
TOR_VERSION="16.0.3"
WEBTUNNEL_VERSION="v0.0.7"
# sing-box and Xray stay on the versions OnionHop's configs are tested against
# (DependencyManager.SingBoxVersion / XrayVersion), checked against the same SHA-256s.
SING_BOX_VERSION="1.14.4"
XRAY_VERSION="v26.11.9"
SING_BOX_URL="https://github.com/SagerNet/sing-box/releases/download/v$SING_BOX_VERSION/sing-box-$SING_BOX_VERSION-linux-$SING_BOX_ARCH.tar.gz"
XRAY_URL="https://github.com/XTLS/Xray-core/releases/download/$XRAY_VERSION/Xray-linux-$XRAY_ARCH.zip"
CORE_SHA256="
sing-box-1.14.4-linux-amd64.tar.gz 699a1b510aa4396b2176d32d1181920399ebf1e267835da6f3b598d0f7c24968
sing-box-1.14.4-linux-arm64.tar.gz 436441f76ee2f7fe21b5b2d426d3cb261a480455a704865789ad533e4273ec26
sing-box-1.14.4-linux-armv7.tar.gz fd164ed45ebc784f657a3e1d0e0ad0f68afdcff864ee57122c2cfed3ddb80a00
Xray-linux-64.zip b651f7e1d9966ee2c1b1ee1bf8b52c72771824d3065dce96bbc8bcc19ed95f82
Xray-linux-arm64-v8a.zip 64ed6858982a7f5eb85d88b811089063bd4f17561f4c8f44e0f1dc8e6f6430be
Xray-linux-arm32-v7a.zip 19c51e08a6562705fb1cb032a84fd87df21d7e27b194f035be7e754dbe3a97b3
"
ARTI_HOP_REPO_URL="https://github.com/center2055/ArtiHop.git"
# ArtiHop 0.3.0 (Arti 2.8, exit country). Pinned to a commit like everything else here, so a build
# gets the ArtiHop it was tested with and not whatever its main branch holds that day.
ARTI_HOP_COMMIT="4a9f72780764960fb39b0f75615a314c3a9a253f"
SNOWFLAKE_PROXY_PACKAGE="gitlab.torproject.org/tpo/anti-censorship/pluggable-transports/snowflake/v2/proxy@latest"
# Source archives come through GitLab's API: its web archive route sends anonymous requests for a
# commit (conjure is pinned to one) to the sign-in page, which arrived as an 18 KB HTML "archive".
PT_GITLAB_API="https://gitlab.torproject.org/api/v4/projects/tpo%2Fanti-censorship%2Fpluggable-transports%2F"

# Built from source for ARM. Tor and its libraries are pinned to these hashes. Tor, lyrebird and
# conjure match what expert bundle $TOR_VERSION ships for x64.
TOR_SRC_VERSION="0.4.9.17"
TOR_SRC_SHA256="ff372c41ee7013557fe5b7acd96c909950b27a7959c59fcb87c02591682fabe2"
OPENSSL_VERSION="3.5.9"
OPENSSL_SHA256="603f5602e2eef00d77fbd429d34dcd5822bb301757a1bc9cdb24c670f1eb859a"
LIBEVENT_VERSION="2.1.13-stable"
LIBEVENT_SHA256="f7e9383b8c0baa81b687e5b5eecc01beefaf1b19b64151d95ed61647fe7a315c"
ZLIB_VERSION="1.4"
ZLIB_SHA256="02dd159783677a749c04adbdd02b55b8a2bcc7e054f51b76b549199a916ad584"
LYREBIRD_TAG="0.10.0"
CONJURE_COMMIT="14e660f0a64bcbb2b55f01f69c1aafdfd5a6dcfa"

mkdir -p "$TOR_DIR" "$VPN_DIR" "$ARTI_HOP_DIR" "$SNOWFLAKE_DIR" "$PT_DIR" "$TEMP_DIR"

echo "=== OnionHop Linux Dependency Downloader ($TARGET_ARCH) ==="

# download <url> <file> [retries]: curl that fails on HTTP errors and tries again when a server is
# briefly away: a 502 from gitlab.torproject.org once failed a release build that a rerun fixed.
# curl doubles its wait from one second, so the default of 8 retries rides out about four minutes.
# --retry-all-errors (curl 7.71 and later) adds what --retry alone leaves out, such as a reset
# connection; an older curl goes without it.
CURL_RETRY_ALL=""
case "$(curl --help all 2>/dev/null)" in
    *--retry-all-errors*) CURL_RETRY_ALL="--retry-all-errors" ;;
esac
download() {
    curl -fL --connect-timeout 30 --retry "${3:-8}" $CURL_RETRY_ALL "$1" -o "$2"
}

# fetch_verified <url> <sha256> <file> [retries]: download, and refuse anything that does not match
# the hash.
fetch_verified() {
    download "$1" "$3" "$4"
    echo "$2  $3" | sha256sum -c -
}

# core_sha256 <url>: the pinned SHA-256 of a sing-box/Xray asset, empty when none is pinned.
core_sha256() {
    echo "$CORE_SHA256" | awk -v name="$(basename "$1")" '$1 == name { print $2 }'
}

# go_build <source dir> <package> <output> [extra ldflags]: a static build for the target architecture.
go_build() {
    (cd "$1" && CGO_ENABLED=0 GOOS=linux GOARCH="$GO_ARCH" GOARM="$GO_ARM" go build -trimpath -ldflags "-s -w $4" -o "$3" "$2")
}

# gitlab_source <project> <ref>: unpack a pluggable transport's source archive; prints its directory.
# Chained with && because set -e does not reach into the $(...) this runs in.
gitlab_source() {
    local dir="$TEMP_DIR/$1-src"
    mkdir -p "$dir" \
        && download "${PT_GITLAB_API}$1/repository/archive.tar.gz?sha=$2" "$TEMP_DIR/$1-src.tar.gz" \
        && tar -xzf "$TEMP_DIR/$1-src.tar.gz" -C "$dir" --strip-components=1 \
        && echo "$dir"
}

# Cross-compiles tor with OpenSSL, libevent and zlib linked in statically, so the binary needs nothing
# but the C library, like the expert bundle's tor.
build_tor_from_source() {
    local prefix="$TEMP_DIR/sysroot" jobs time_flags=""
    jobs="$(nproc 2>/dev/null || echo 2)"
    # 32-bit ARM: a 64-bit time_t, so dates past 2038 work (Debian 13 builds its armhf packages so).
    if [ "$TARGET_ARCH" = "arm" ]; then
        time_flags="-D_FILE_OFFSET_BITS=64 -D_TIME_BITS=64"
    fi
    mkdir -p "$prefix"

    echo "Building zlib $ZLIB_VERSION..."
    fetch_verified "https://github.com/madler/zlib/releases/download/v$ZLIB_VERSION/zlib-$ZLIB_VERSION.tar.gz" "$ZLIB_SHA256" "$TEMP_DIR/zlib.tar.gz"
    tar -xzf "$TEMP_DIR/zlib.tar.gz" -C "$TEMP_DIR"
    (cd "$TEMP_DIR/zlib-$ZLIB_VERSION" \
        && CHOST="$CROSS" CFLAGS="-O2 -fPIC $time_flags" ./configure --static --prefix="$prefix" \
        && make -j"$jobs" && make install)

    echo "Building OpenSSL $OPENSSL_VERSION..."
    fetch_verified "https://github.com/openssl/openssl/releases/download/openssl-$OPENSSL_VERSION/openssl-$OPENSSL_VERSION.tar.gz" "$OPENSSL_SHA256" "$TEMP_DIR/openssl.tar.gz"
    tar -xzf "$TEMP_DIR/openssl.tar.gz" -C "$TEMP_DIR"
    # shellcheck disable=SC2086 # time_flags holds separate compiler flags
    (cd "$TEMP_DIR/openssl-$OPENSSL_VERSION" \
        && ./Configure "$OPENSSL_TARGET" no-shared no-tests no-docs no-apps \
            --cross-compile-prefix="$CROSS-" --prefix="$prefix" --libdir=lib $time_flags \
        && make -j"$jobs" && make install_dev)

    echo "Building libevent $LIBEVENT_VERSION..."
    fetch_verified "https://github.com/libevent/libevent/releases/download/release-$LIBEVENT_VERSION/libevent-$LIBEVENT_VERSION.tar.gz" "$LIBEVENT_SHA256" "$TEMP_DIR/libevent.tar.gz"
    tar -xzf "$TEMP_DIR/libevent.tar.gz" -C "$TEMP_DIR"
    (cd "$TEMP_DIR/libevent-$LIBEVENT_VERSION" \
        && ./configure --host="$CROSS" --prefix="$prefix" --disable-shared --enable-static --with-pic \
            --disable-openssl --disable-samples --disable-libevent-regress --disable-debug-mode \
            CFLAGS="-O2 $time_flags" \
        && make -j"$jobs" && make install)

    echo "Building tor $TOR_SRC_VERSION..."
    local tor_archive="$TEMP_DIR/tor-src.tar.gz"
    # dist.torproject.org only keeps current releases; older ones move to the archive. A miss there
    # is expected, so that try gets a single retry.
    if ! fetch_verified "https://dist.torproject.org/tor-$TOR_SRC_VERSION.tar.gz" "$TOR_SRC_SHA256" "$tor_archive" 1; then
        fetch_verified "https://archive.torproject.org/tor-package-archive/tor-$TOR_SRC_VERSION.tar.gz" "$TOR_SRC_SHA256" "$tor_archive"
    fi
    tar -xzf "$tor_archive" -C "$TEMP_DIR"
    # The compiler, ar and strip carry the target prefix, but pkg-config is the host's, which tor's
    # toolchain name check rejects; it is pointed at the libraries built above instead.
    (cd "$TEMP_DIR/tor-$TOR_SRC_VERSION" \
        && PKG_CONFIG_LIBDIR="$prefix/lib/pkgconfig" ./configure --host="$CROSS" --prefix="$prefix" \
            --disable-tool-name-check \
            --enable-static-libevent --with-libevent-dir="$prefix" \
            --enable-static-openssl --with-openssl-dir="$prefix" \
            --enable-static-zlib --with-zlib-dir="$prefix" \
            --disable-asciidoc --disable-manpage --disable-html-manual \
            --disable-lzma --disable-zstd --disable-systemd --disable-seccomp --disable-libscrypt \
            --disable-unittests --disable-module-dirauth \
            CFLAGS="-O2 $time_flags" \
        && make -j"$jobs" \
        && "$CROSS-strip" -o "$TOR_DIR/tor" src/app/tor)

    echo "tor links against:"
    "$CROSS-readelf" -d "$TOR_DIR/tor" | grep NEEDED || true
}

# 1. Tor Expert Bundle
# dist.torproject.org only serves the *current* releases, so an older pinned version gets rotated off
# it and the download silently returns a tiny error page (-> "gzip: stdin: not in gzip format"). The
# archive host keeps every version forever, so fall back to it. -f makes curl fail on HTTP errors
# instead of saving the error page, and gzip -t verifies we actually got a real tarball. A miss on
# dist is expected, so that try gets a single retry.
# On ARM only its architecture-independent files are used: geoip, geoip6 and pt_config.json.
echo "Downloading Tor Expert Bundle ($TOR_VERSION)..."
TOR_ARCHIVE="$TEMP_DIR/tor.tar.gz"
TOR_REL="$TOR_VERSION/tor-expert-bundle-linux-x86_64-$TOR_VERSION.tar.gz"
download "https://dist.torproject.org/torbrowser/$TOR_REL" "$TOR_ARCHIVE" 1 || true
if ! gzip -t "$TOR_ARCHIVE" 2>/dev/null; then
    echo "  dist.torproject.org did not serve $TOR_VERSION; falling back to archive.torproject.org..."
    download "https://archive.torproject.org/tor-package-archive/torbrowser/$TOR_REL" "$TOR_ARCHIVE"
fi
tar -xzf "$TOR_ARCHIVE" -C "$TEMP_DIR"

# geoip/geoip6 live under data/ in the Linux Tor expert bundle (verified on Linux).
cp "$TEMP_DIR/data/geoip" "$TOR_DIR/"
cp "$TEMP_DIR/data/geoip6" "$TOR_DIR/"

if [ "$TARGET_ARCH" = "x64" ]; then
    cp "$TEMP_DIR/tor/tor" "$TOR_DIR/"
    cp "$TEMP_DIR/tor/tor-gencert" "$TOR_DIR/" 2>/dev/null || true

    # Bundle the shared libraries the expert-bundle tor is built against (libssl/libcrypto/libevent).
    # Without these, tor falls back to the system libs and can fail with errors like
    # "undefined symbol: evutil_secure_rng_add_bytes" when the host libevent is older/incompatible.
    # tor has no rpath: TorService puts this folder on LD_LIBRARY_PATH when it starts tor.
    cp "$TEMP_DIR/tor/"*.so* "$TOR_DIR/" 2>/dev/null || true

    echo "Installing Pluggable Transports..."
    cp -r "$TEMP_DIR/tor/pluggable_transports/"* "$PT_DIR/"

    # Handle renamed binaries
    if [ ! -f "$PT_DIR/lyrebird" ] && [ -f "$PT_DIR/obfs4proxy" ]; then
        mv "$PT_DIR/obfs4proxy" "$PT_DIR/lyrebird"
    fi
else
    build_tor_from_source

    cp "$TEMP_DIR/tor/pluggable_transports/pt_config.json" "$PT_DIR/"
    cp "$TEMP_DIR/tor/pluggable_transports/"README* "$PT_DIR/" 2>/dev/null || true

    # lyrebird also carries Snowflake and webtunnel, as in the expert bundle.
    echo "Building lyrebird ($LYREBIRD_TAG)..."
    LYREBIRD_SRC=$(gitlab_source lyrebird "$LYREBIRD_TAG")
    go_build "$LYREBIRD_SRC" ./cmd/lyrebird "$PT_DIR/lyrebird" "-X main.lyrebirdVersion=${LYREBIRD_TAG#lyrebird-}"

    echo "Building conjure-client..."
    CONJURE_SRC=$(gitlab_source conjure "$CONJURE_COMMIT")
    go_build "$CONJURE_SRC" ./client "$PT_DIR/conjure-client"
fi

# 2. Webtunnel client
if command -v go >/dev/null 2>&1; then
    echo "Building webtunnel-client from source ($WEBTUNNEL_VERSION)..."
    WEBTUNNEL_SRC=$(gitlab_source webtunnel "$WEBTUNNEL_VERSION")
    go_build "$WEBTUNNEL_SRC" ./main/client "$PT_DIR/webtunnel-client"
else
    echo "Go not found, skipping webtunnel-client build."
fi

# 3. Dnstt client
if command -v go >/dev/null 2>&1; then
    echo "Building dnstt-client from source..."
    DNSTT_CLONE="$TEMP_DIR/dnstt"
    git clone https://www.bamsoftware.com/git/dnstt.git "$DNSTT_CLONE"
    go_build "$DNSTT_CLONE/dnstt-client" . "$PT_DIR/dnstt-client"
else
    echo "Go not found, skipping dnstt-client build."
fi

# 4. Sing-box
echo "Downloading Sing-box..."
SB_ARCHIVE="$TEMP_DIR/sing-box.tar.gz"
fetch_verified "$SING_BOX_URL" "$(core_sha256 "$SING_BOX_URL")" "$SB_ARCHIVE"
tar -xzf "$SB_ARCHIVE" -C "$TEMP_DIR"
SB_SRC_DIR=$(find "$TEMP_DIR" -maxdepth 1 -type d -name "sing-box-*")
cp "$SB_SRC_DIR/sing-box" "$VPN_DIR/"

# 5. Xray
echo "Downloading Xray..."
XRAY_ARCHIVE="$TEMP_DIR/xray.zip"
fetch_verified "$XRAY_URL" "$(core_sha256 "$XRAY_URL")" "$XRAY_ARCHIVE"
unzip -q -o "$XRAY_ARCHIVE" -d "$TEMP_DIR/xray_ext"
cp "$TEMP_DIR/xray_ext/xray" "$VPN_DIR/"

# 6. ArtiHop
if command -v cargo >/dev/null 2>&1; then
    echo "Building ArtiHop engine..."
    ARTI_HOP_CLONE="$TEMP_DIR/ArtiHop"
    git init -q "$ARTI_HOP_CLONE"
    git -C "$ARTI_HOP_CLONE" fetch -q --depth 1 "$ARTI_HOP_REPO_URL" "$ARTI_HOP_COMMIT"
    git -C "$ARTI_HOP_CLONE" checkout -q FETCH_HEAD
    pushd "$ARTI_HOP_CLONE"
    if [ -n "$RUST_TARGET" ]; then
        if command -v rustup >/dev/null 2>&1; then
            rustup target add "$RUST_TARGET"
        fi
        # Cargo and the cc crate (ring, sqlite, zstd) read the cross tools from these variables.
        RUST_TARGET_UPPER=$(echo "$RUST_TARGET" | tr 'a-z-' 'A-Z_')
        export "CARGO_TARGET_${RUST_TARGET_UPPER}_LINKER=$CROSS-gcc"
        export "CC_${RUST_TARGET//-/_}=$CROSS-gcc"
        export "AR_${RUST_TARGET//-/_}=$CROSS-ar"
        cargo build --release --target "$RUST_TARGET"
        cp "target/$RUST_TARGET/release/artihop" "$ARTI_HOP_DIR/"
    else
        cargo build --release
        cp "target/release/artihop" "$ARTI_HOP_DIR/"
    fi
    popd
else
    echo "Cargo not found, skipping ArtiHop build."
fi

# 7. Snowflake proxy
if command -v go >/dev/null 2>&1; then
    echo "Building Snowflake volunteer proxy..."
    # go install puts a cross-compiled binary in bin/linux_<arch>/, and refuses to when GOBIN is set.
    (unset GOBIN; CGO_ENABLED=0 GOOS=linux GOARCH="$GO_ARCH" GOARM="$GO_ARM" go install -trimpath -ldflags "-s -w" "$SNOWFLAKE_PROXY_PACKAGE")
    GO_BIN_DIR="$(go env GOPATH)/bin"
    if [ -f "$GO_BIN_DIR/linux_$GO_ARCH/proxy" ]; then
        cp "$GO_BIN_DIR/linux_$GO_ARCH/proxy" "$SNOWFLAKE_DIR/snowflake-proxy"
    else
        cp "$GO_BIN_DIR/proxy" "$SNOWFLAKE_DIR/snowflake-proxy"
    fi
else
    echo "Go not found, skipping Snowflake proxy build."
fi

# Update pt_config.json
PT_CONFIG="$PT_DIR/pt_config.json"
if [ -f "$PT_CONFIG" ]; then
    echo "Updating pt_config.json for Linux..."
    # Replace .exe with empty string for Linux binaries in pt_config.json
    sed -i 's/\.exe//g' "$PT_CONFIG"
fi

# Set executable permissions
chmod +x "$TOR_DIR/tor" "$TOR_DIR/tor-gencert" 2>/dev/null || true
chmod +x "$PT_DIR/"*
chmod +x "$VPN_DIR/sing-box" "$VPN_DIR/xray"
[ -f "$ARTI_HOP_DIR/artihop" ] && chmod +x "$ARTI_HOP_DIR/artihop"
[ -f "$SNOWFLAKE_DIR/snowflake-proxy" ] && chmod +x "$SNOWFLAKE_DIR/snowflake-proxy"

# The expert bundle's files are owner-only (0700), so only whoever unpacked a package could read
# Tor, its libraries and geoip: an install unpacked with sudo for a service user failed to start.
chmod -R a+rX "$TOR_DIR" "$VPN_DIR" "$ARTI_HOP_DIR" "$SNOWFLAKE_DIR"

# Cleanup temp downloads (mirrors the Windows script).
rm -rf "$TEMP_DIR"

echo "Done! Linux binaries updated."
