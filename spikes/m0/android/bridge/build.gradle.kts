plugins {
    id("com.android.library")
    id("org.jetbrains.kotlin.android")
}
android {
    namespace = "dev.bindery.core"
    compileSdk = 36
    defaultConfig {
        minSdk = 28
        consumerProguardFiles("consumer-rules.pro")
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}
kotlin { jvmToolchain(17) }
// D16: Kotlin stdlib must come from NuGet, never inside the AAR — compileOnly.
dependencies { compileOnly("org.jetbrains.kotlin:kotlin-stdlib:2.0.21") }
