// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

import org.jetbrains.kotlin.gradle.dsl.JvmTarget
import org.jetbrains.kotlin.gradle.tasks.KotlinCompile

plugins {
    id("com.android.application") version "8.13.2"
    id("org.jetbrains.kotlin.android") version "2.2.21"
    id("org.jetbrains.kotlin.plugin.compose") version "2.2.21"
}

val requestedAbi = providers.gradleProperty("rpAbi").orNull
val supported = setOf("arm64-v8a", "x86_64")

require(requestedAbi == null || requestedAbi in supported) { "Unsupported ABI: $requestedAbi" }

val architectures = requestedAbi?.let { setOf(it) } ?: supported
val cache = layout.projectDirectory.dir(".cache")
val generated = layout.buildDirectory.dir("generated/relativeProxy")

val packageFonts =
    tasks.register<Sync>("packageFonts") {
        into(generated.map { it.dir("res/font") })
        from("../shared/fonts") { include("Inter-*.ttf") }
        rename { it.lowercase().replace('-', '_') }
    }

// APK получает только проверенный нативный модуль, исходники стороннего клиента не подключаются.
val prepareCore =
    tasks.register<Exec>("prepareCore") {
        val python =
            providers
                .environmentVariable("PYTHON")
                .orElse(
                    if (System.getProperty("os.name").startsWith("Windows")) "python" else "python3"
                )
        commandLine(listOf(python.get(), "prepare.py") + architectures)
    }

val packageNotices =
    tasks.register<Sync>("packageNotices") {
        into(generated.map { it.dir("assets/licenses") })
        from("../NOTICE.txt", "../LICENSE", "../desktop/licenses/Inter.txt", "../desktop/licenses/Lucide.txt")
        from("licenses") { include("sing-box-COPYING", "kotlin-LICENSE", "zxing-LICENSE") }
    }

val deviceSources =
    tasks.register<Sync>("deviceSources") {
        into(generated.map { it.dir("device") })
        from("tests/device") { include("*.kt") }
        from("tests/ManagedTests.kt")
    }

android {
    namespace = "app.relativeproxy"
    compileSdk = 36

    defaultConfig {
        applicationId = "app.relativeproxy"
        minSdk = 29
        targetSdk = 36
        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"
        ndk { abiFilters.addAll(architectures) }
    }
    buildTypes {
        debug { applicationIdSuffix = ".debug" }
        release {
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(
                getDefaultProguardFile("proguard-android-optimize.txt"),
                "proguard-rules.pro",
            )
        }
        create("deviceCheck") {
            initWith(getByName("release"))
            signingConfig = signingConfigs.getByName("debug")
            applicationIdSuffix = ".checks"
            matchingFallbacks += "release"
        }
    }
    sourceSets {
        getByName("main") {
            manifest.srcFile("AndroidManifest.xml")
            java.setSrcDirs(listOf("src"))
            res.setSrcDirs(listOf("res", generated.map { it.dir("res") }))
            assets.setSrcDirs(
                listOf(
                    "../shared/catalog",
                    "../shared/art",
                    "../desktop/extension/appearance",
                    generated.map { it.dir("assets") },
                )
            )
            jniLibs.srcDir(cache.dir("native"))
        }
        getByName("androidTest") {
            java.srcDirs("uiTests", "testData")
            assets.srcDir("../shared/tests")
        }
        getByName("deviceCheck") {
            manifest.srcFile("tests/device/AndroidManifest.xml")
            java.srcDirs(generated.map { it.dir("device") }, "testData")
        }
    }
    buildFeatures { compose = true }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    packaging {
        jniLibs {
            useLegacyPackaging = true
            keepDebugSymbols += "**/libbox.so"
        }
    }
    testOptions {
        unitTests.all {
            it.workingDir(cache.asFile)
            it.testLogging.showStandardStreams = true
            it.systemProperty("rp.desktop", providers.gradleProperty("rpDesktop").orElse("").get())
            it.systemProperty("rp.qr", providers.gradleProperty("rpQr").orElse("").get())
            it.outputs.upToDateWhen { false }
        }
        animationsDisabled = true
    }
}

kotlin {
    compilerOptions { jvmTarget.set(JvmTarget.JVM_17) }
    sourceSets.getByName("test").kotlin {
        srcDir("tests")
        exclude("device/**")
    }
}

// В JVM-тестах QR с компьютера читается через javax.imageio из java.desktop.
tasks
    .withType<KotlinCompile>()
    .matching { it.name.endsWith("UnitTestKotlin") }
    .configureEach {
        compilerOptions.noJdk.set(false)
    }

tasks.named("preBuild") { dependsOn(prepareCore, packageNotices, packageFonts) }

tasks.matching { it.name == "preDeviceCheckBuild" }.configureEach { dependsOn(deviceSources) }

dependencies {
    val compose = platform("androidx.compose:compose-bom:2025.10.01")
    implementation(compose)
    implementation("androidx.core:core-ktx:1.15.0")
    implementation("androidx.activity:activity-compose:1.11.0")
    implementation("androidx.lifecycle:lifecycle-viewmodel-compose:2.9.4")
    implementation("androidx.lifecycle:lifecycle-runtime-compose:2.9.4")
    implementation("androidx.compose.material3:material3")
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.foundation:foundation")
    implementation("androidx.compose.animation:animation")
    implementation("com.google.zxing:core:3.5.3")
    implementation(files("libs/box.jar"))

    testImplementation("junit:junit:4.13.2")
    testImplementation("org.json:json:20250517")
    androidTestImplementation(compose)
    androidTestImplementation("androidx.compose.ui:ui-test-junit4")
    androidTestImplementation("androidx.test:runner:1.7.0")
    androidTestImplementation("androidx.test.ext:junit:1.3.0")
    debugImplementation("androidx.compose.ui:ui-test-manifest")
}
