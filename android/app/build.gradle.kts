plugins {
    alias(libs.plugins.android.application)
    alias(libs.plugins.kotlin.android)
    alias(libs.plugins.kotlin.compose)
    alias(libs.plugins.paparazzi)
}

android {
    namespace = "top.xueshg.mousesar"
    compileSdk = 36

    defaultConfig {
        applicationId = "top.xueshg.mousesar"
        minSdk = 28
        targetSdk = 36
        // The release workflow passes these from the tag (scripts/release/release.py).
        versionCode = (findProperty("mousesar.versionCode") as String?)?.toInt() ?: 1
        versionName = findProperty("mousesar.versionName") as String? ?: "0.1.0"
    }

    // Release APKs are signed with one fixed key so updates install over older versions.
    // The key lives in GitHub Secrets; see docs/release.md. Without these env vars the
    // release APK is left unsigned.
    val releaseKeystore = System.getenv("MOUSESAR_KEYSTORE_FILE")
    signingConfigs {
        if (releaseKeystore != null) {
            create("release") {
                storeFile = file(releaseKeystore)
                storePassword = System.getenv("MOUSESAR_KEYSTORE_PASSWORD")
                keyAlias = System.getenv("MOUSESAR_KEY_ALIAS")
                keyPassword = System.getenv("MOUSESAR_KEY_PASSWORD")
            }
        }
    }

    buildTypes {
        release {
            signingConfig = signingConfigs.findByName("release")
        }
    }

    buildFeatures {
        compose = true
    }

    testOptions {
        unitTests.all { it.useJUnitPlatform() }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}

kotlin {
    jvmToolchain(17)
}

dependencies {
    implementation(project(":core"))
    implementation(libs.androidx.core.ktx)
    implementation(libs.androidx.activity.compose)
    implementation(platform(libs.androidx.compose.bom))
    implementation(libs.androidx.compose.ui)
    implementation(libs.androidx.compose.material3)
    implementation(libs.zxing.android.embedded)
    implementation(libs.kyant.backdrop)
    implementation(libs.kyant.shapes)
    testImplementation(libs.junit.jupiter)
    testRuntimeOnly(libs.junit.platform.launcher)
    // Paparazzi screenshot tests (JUnit 4 rules, run on the JUnit Platform through the vintage engine).
    testImplementation(libs.junit4)
    testRuntimeOnly(libs.junit.vintage)
}

// Paparazzi's renderer needs Java 21; the app itself still targets Java 17.
tasks.withType<Test>().configureEach {
    javaLauncher.set(javaToolchains.launcherFor { languageVersion.set(JavaLanguageVersion.of(21)) })
}
