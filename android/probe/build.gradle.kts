plugins {
    alias(libs.plugins.android.application)
}

// Only for tests: another app on the same phone, which can tell what the VPN does to its traffic.
android {
    namespace = "io.github.center2055.onionhop.probe"
    compileSdk = 37
    compileSdkMinor = 1
    buildToolsVersion = "37.0.0"

    defaultConfig {
        applicationId = "io.github.center2055.onionhop.probe"
        minSdk = 26
        targetSdk = 36
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}
