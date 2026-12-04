// A closed-source SDK shipped as an AAR (manifest + classes), written in Java: no Kotlin stdlib.
plugins { id("com.android.library") }
android {
    namespace = "com.contoso.analytics"
    compileSdk = 36
    defaultConfig { minSdk = 21 }
    compileOptions { sourceCompatibility = JavaVersion.VERSION_11; targetCompatibility = JavaVersion.VERSION_11 }
}
