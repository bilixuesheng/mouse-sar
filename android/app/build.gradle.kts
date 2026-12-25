plugins {
    alias(libs.plugins.android.application)
    alias(libs.plugins.kotlin.android)
    alias(libs.plugins.kotlin.compose)
    alias(libs.plugins.paparazzi)
}

android {
    namespace = "top.xueshg.mousesar"
    compileSdk = 37

    defaultConfig {
        applicationId = "top.xueshg.mousesar"
        minSdk = 28
        targetSdk = 36
        // From the VERSION file at the root of the repository; the release workflow passes the tag's instead. The code
        // is computed as in scripts/release/release.py.
        val version = rootDir.resolve("../VERSION").readText().trim()
        val (major, minor, patch) = version.split(".").map(String::toInt)
        versionCode = (findProperty("mousesar.versionCode") as String?)?.toInt() ?: (major * 10000 + minor * 100 + patch)
        versionName = findProperty("mousesar.versionName") as String? ?: version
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
            // Compose is written for R8 to take apart: without it every frame runs several times the code.
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
            signingConfig = signingConfigs.findByName("release")
        }
    }

    buildFeatures {
        compose = true
    }

    testOptions {
        unitTests.all { it.useJUnitPlatform() }
        unitTests.isIncludeAndroidResources = true
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}

kotlin {
    jvmToolchain(17)
    // Buttons and rows whose corners change while pressed.
    compilerOptions.optIn.add("androidx.compose.material3.ExperimentalMaterial3ExpressiveApi")
}

dependencies {
    implementation(project(":core"))
    implementation(libs.androidx.core.ktx)
    implementation(libs.androidx.core.splashscreen)
    implementation(libs.androidx.activity.compose)
    implementation(platform(libs.androidx.compose.bom))
    implementation(libs.androidx.compose.ui)
    implementation(libs.androidx.compose.material3)
    implementation(libs.zxing.android.embedded)
    implementation(libs.kyant.backdrop)
    testImplementation(libs.junit.jupiter)
    testRuntimeOnly(libs.junit.platform.launcher)
    // Paparazzi screenshot tests (JUnit 4 rules, run on the JUnit Platform through the vintage engine).
    testImplementation(libs.junit4)
    testRuntimeOnly(libs.junit.vintage)
    // Tests that touch the screens (Robolectric, JUnit 4 as well).
    testImplementation(libs.robolectric)
    testImplementation(platform(libs.androidx.compose.bom))
    testImplementation(libs.androidx.compose.ui.test.junit4)
}

// Paparazzi's renderer needs Java 21; the app itself still targets Java 17.
tasks.withType<Test>().configureEach {
    javaLauncher.set(javaToolchains.launcherFor { languageVersion.set(JavaLanguageVersion.of(21)) })
}
