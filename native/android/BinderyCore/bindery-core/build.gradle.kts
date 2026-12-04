import org.jetbrains.kotlin.gradle.dsl.JvmTarget
import org.jetbrains.kotlin.gradle.dsl.KotlinVersion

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
    testOptions { unitTests.isReturnDefaultValues = true }
}

kotlin {
    compilerOptions {
        jvmTarget.set(JvmTarget.JVM_17)
        // The lowest supported API level: the app may pick any newer stdlib through NuGet (§6.5).
        apiVersion.set(KotlinVersion.KOTLIN_2_0)
        languageVersion.set(KotlinVersion.KOTLIN_2_0)
        explicitApi()
    }
}

// The codec tests compile against the generated models of the Engine golden files, like the Swift ones.
val goldenModels = tasks.register<Sync>("goldenModels") {
    from(rootProject.file("../../../tests/Bindery.Engine.Tests/Golden/kotlin/BinderyModels.kt"))
    into(layout.buildDirectory.dir("golden/kotlin"))
}
android.sourceSets.getByName("test").kotlin.srcDir(layout.buildDirectory.dir("golden/kotlin"))
tasks.matching { it.name.endsWith("UnitTestKotlin") }.configureEach { dependsOn(goldenModels) }

// D16: Kotlin stdlib and coroutines come from NuGet (Xamarin.Kotlin.StdLib, Xamarin.KotlinX.Coroutines.Android),
// never from the AAR: compileOnly.
dependencies {
    compileOnly("org.jetbrains.kotlin:kotlin-stdlib:2.0.21")
    compileOnly("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.10.2")
    testImplementation("org.jetbrains.kotlin:kotlin-stdlib:2.0.21")
    testImplementation("org.jetbrains.kotlinx:kotlinx-coroutines-core:1.10.2")
    testImplementation("junit:junit:4.13.2")
    testImplementation("org.json:json:20250517") // android.jar only has stubs of org.json
}
