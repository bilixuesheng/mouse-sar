// Pure Kotlin/JVM module: protocol codec and gesture recognizer. No Android framework classes.
plugins {
    alias(libs.plugins.kotlin.jvm)
}

kotlin {
    jvmToolchain(17)
}

dependencies {
    testImplementation(libs.junit.jupiter)
    testRuntimeOnly(libs.junit.platform.launcher)
}

tasks.test {
    useJUnitPlatform()
    systemProperty("mousesar.goldenSamples", rootDir.resolve("../protocol/golden-samples.txt").absolutePath)
    inputs.file(rootDir.resolve("../protocol/golden-samples.txt"))
}
