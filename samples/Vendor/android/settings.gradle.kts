// Stand-in vendor SDKs for Android, the counterparts of the XCFrameworks in ../ContosoAnalytics and ../ContosoCrypto.
pluginManagement { repositories { google(); mavenCentral(); gradlePluginPortal() } }
dependencyResolutionManagement { repositories { google(); mavenCentral() } }
rootProject.name = "contoso-vendor"
include(":analytics", ":crypto")
