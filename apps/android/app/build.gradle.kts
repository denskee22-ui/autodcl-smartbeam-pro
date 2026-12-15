import java.util.Properties

plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

// Release signing key lives OUTSIDE the repository (see apps/android/README.md). Without it, only debug builds are signed.
val signingProps = Properties().apply {
    val f = File(System.getProperty("user.home"), ".smartbeam-android/keystore.properties")
    if (f.exists()) f.inputStream().use { load(it) }
}

android {
    namespace = "com.autodcl.smartbeam"
    compileSdk = 35

    defaultConfig {
        applicationId = "com.autodcl.smartbeam"
        minSdk = 26
        targetSdk = 35
        versionCode = 2
        versionName = "0.1.6"
    }

    signingConfigs {
        if (signingProps.isNotEmpty()) {
            create("release") {
                storeFile = File(signingProps.getProperty("storeFile"))
                storePassword = signingProps.getProperty("storePassword")
                keyAlias = signingProps.getProperty("keyAlias")
                keyPassword = signingProps.getProperty("keyPassword")
            }
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = false
            if (signingProps.isNotEmpty()) signingConfig = signingConfigs.getByName("release")
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions { jvmTarget = "17" }

    testOptions { unitTests.isReturnDefaultValues = true }
}

dependencies {
    implementation("com.squareup.okhttp3:okhttp:4.12.0")   // WebSocket over TLS with a pinned trust manager
    implementation("com.google.zxing:core:3.5.3")          // QR decoding of the pairing code
    testImplementation("junit:junit:4.13.2")
    testImplementation("org.json:json:20240303")           // org.json is part of Android; JVM unit tests need a real copy
}
