import org.jetbrains.kotlin.gradle.dsl.JvmTarget

plugins {
    alias(libs.plugins.android.application)
    alias(libs.plugins.kotlin.compose)
    alias(libs.plugins.kotlin.serialization)
}

// major * 1000000 + minor * 10000 + patch * 100 + build; build 1..89 = beta, 90 = final. The same for every APK of a
// build, so people can move between the universal APK and the one for their device.
val appVersionName = "3.13.0-beta.3"
val appVersionCode = 3_13_00_03

android {
    namespace = "io.github.center2055.onionhop"
    compileSdk = 37
    compileSdkMinor = 1
    buildToolsVersion = "37.0.0"

    defaultConfig {
        applicationId = "io.github.center2055.onionhop"
        minSdk = 26
        targetSdk = 36
        versionCode = appVersionCode
        versionName = appVersionName
        // A store tells people about new versions itself: build with -PforStore for one.
        buildConfigField("boolean", "CHECKS_FOR_UPDATES", (!project.hasProperty("forStore")).toString())
        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"
    }
    androidResources { generateLocaleConfig = true }
    buildFeatures {
        compose = true
        buildConfig = true
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    val releaseKeystore = System.getenv("ONIONHOP_KEYSTORE")
    signingConfigs {
        // Not a secret: it only lets test builds from different machines update each other.
        create("test") {
            storeFile = rootProject.file("ci/test-key.keystore")
            storePassword = "onionhop-test"
            keyAlias = "test"
            keyPassword = "onionhop-test"
        }
        if (releaseKeystore != null) {
            create("release") {
                storeFile = file(releaseKeystore)
                storePassword = System.getenv("ONIONHOP_KEYSTORE_PASSWORD")
                keyAlias = System.getenv("ONIONHOP_KEY_ALIAS")
                keyPassword = System.getenv("ONIONHOP_KEY_PASSWORD")
            }
        }
    }
    buildTypes {
        debug {
            applicationIdSuffix = ".debug"
            signingConfig = signingConfigs.getByName("test")
        }
        release {
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
            if (releaseKeystore != null) signingConfig = signingConfigs.getByName("release")
        }
        // The release build as testers get it: same code, a test key and its own app id beside the real app.
        create("preview") {
            initWith(getByName("release"))
            applicationIdSuffix = ".test"
            signingConfig = signingConfigs.getByName("test")
            matchingFallbacks += "release"
        }
    }
    splits {
        abi {
            isEnable = true
            reset()
            include("arm64-v8a", "armeabi-v7a", "x86_64")
            isUniversalApk = true
        }
    }
    packaging {
        jniLibs {
            // Tor and lyrebird are programs: Android only lets an app execute files it extracted at install time.
            useLegacyPackaging = true
            // The Tor Project has no 32-bit x86 build: better no install there than an app without Tor.
            excludes += "lib/x86/**"
            keepDebugSymbols += listOf("**/libTor.so", "**/libLyrebird.so")
        }
    }
}

kotlin { compilerOptions { jvmTarget.set(JvmTarget.JVM_17) } }

dependencies {
    implementation(project(":core"))
    implementation(project(":hev"))
    implementation(platform(libs.compose.bom))
    androidTestImplementation(platform(libs.compose.bom))
    implementation(libs.compose.ui)
    implementation(libs.compose.foundation)
    implementation(libs.compose.material3)
    implementation(libs.compose.navsuite)
    implementation(libs.compose.ui.tooling.preview)
    debugImplementation(libs.compose.ui.tooling)
    debugImplementation(libs.compose.ui.test.manifest)
    implementation(libs.activity.compose)
    implementation(libs.lifecycle.runtime.compose)
    implementation(libs.lifecycle.viewmodel.compose)
    implementation(libs.lifecycle.viewmodel.nav3)
    implementation(libs.nav3.runtime)
    implementation(libs.nav3.ui)
    implementation(libs.core.ktx)
    implementation(libs.appcompat)
    implementation(libs.splashscreen)
    implementation(libs.datastore)
    implementation(libs.coroutines)
    implementation(libs.serialization.json)
    implementation(libs.okhttp)
    implementation(libs.profileinstaller)
    testImplementation(libs.junit)
    testImplementation(libs.coroutines.test)
    androidTestImplementation(libs.test.runner)
    androidTestImplementation(libs.test.ext.junit)
    androidTestImplementation(libs.uiautomator)
    androidTestImplementation(libs.compose.ui.test.junit4)
}
