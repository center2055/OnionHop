import org.jetbrains.kotlin.gradle.dsl.JvmTarget

plugins {
    alias(libs.plugins.kotlin.jvm)
    alias(libs.plugins.kotlin.serialization)
}

java {
    sourceCompatibility = JavaVersion.VERSION_17
    targetCompatibility = JavaVersion.VERSION_17
}
kotlin { compilerOptions { jvmTarget.set(JvmTarget.JVM_17) } }

dependencies {
    implementation(libs.coroutines.core)
    implementation(libs.serialization.json)
    testImplementation(libs.junit)
    testImplementation(libs.coroutines.test)
}

// BridgeAssetsTest reads the bridge lines that the app ships.
val bridgeAssets = rootProject.layout.projectDirectory.dir("app/src/main/assets/bridges")
tasks.test {
    inputs.dir(bridgeAssets).withPathSensitivity(PathSensitivity.RELATIVE)
    systemProperty("bridgeAssets", bridgeAssets.asFile.path)
}
