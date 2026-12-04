// A plain JAR (the counterpart of the static XCFramework).
plugins { `java-library` }
java { sourceCompatibility = JavaVersion.VERSION_11; targetCompatibility = JavaVersion.VERSION_11 }
tasks.jar { archiveBaseName.set("contoso-crypto") }
