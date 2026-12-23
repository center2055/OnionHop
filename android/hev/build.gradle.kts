plugins {
    alias(libs.plugins.android.library)
}

android {
    namespace = "io.github.center2055.onionhop.hev"
    compileSdk = 37
    compileSdkMinor = 1
    buildToolsVersion = "37.0.0"
    ndkVersion = "30.0.16248370"

    defaultConfig {
        minSdk = 26
        consumerProguardFiles("consumer-rules.pro")
        externalNativeBuild {
            ndkBuild {
                abiFilters("arm64-v8a", "armeabi-v7a", "x86_64")
                targets("hev-socks5-tunnel")
            }
        }
    }
    externalNativeBuild { ndkBuild { path = file("src/main/jni/Android.mk") } }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}
