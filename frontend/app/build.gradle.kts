import java.net.URI

plugins {
    alias(libs.plugins.android.application)
}

fun apiUrl(property: String, fallback: String, httpsOnly: Boolean = false): String {
    val value = providers.gradleProperty(property).orElse(fallback).get().trim().trimEnd('/') + "/"
    val uri = URI(value)
    require(uri.host != null && uri.userInfo == null && uri.query == null && uri.fragment == null &&
        (uri.scheme == "https" || (!httpsOnly && uri.scheme == "http"))) {
        "$property must be an absolute API URL with an allowed scheme."
    }
    return "\"$value\""
}

android {
    buildFeatures {
        viewBinding = true
        buildConfig = true
    }

    namespace = "com.bloodlink.app"
    compileSdk {
        version = release(37)
    }

    defaultConfig {
        applicationId = "com.bloodlink.app"
        minSdk = 26
        targetSdk = 37
        versionCode = 1
        versionName = "1.0"

        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"
    }

    buildTypes {
        debug {
            if (providers.gradleProperty("bloodlinkIsolatedSmoke").orNull == "true") {
                applicationIdSuffix = ".smoke"
            }
            // Default to the host API forwarded over USB with adb reverse.
            buildConfigField("String", "API_BASE_URL", apiUrl("bloodlinkDebugApiUrl", "http://127.0.0.1:5087/"))
        }
        release {
            buildConfigField("String", "API_BASE_URL", apiUrl("bloodlinkReleaseApiUrl", "https://localhost/", httpsOnly = true))
            optimization {
                enable = true
                packageScope = setOf("androidx.**", "kotlin.**", "kotlinx.**")
            }
        }
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_11
        targetCompatibility = JavaVersion.VERSION_11
    }
}

dependencies {
    implementation(libs.retrofit.core)
    implementation(libs.retrofit.gson)
    implementation(libs.okhttp)
    implementation(libs.signalr)
    implementation(libs.androidx.lifecycle.viewmodel)
    implementation(libs.androidx.lifecycle.runtime)
    implementation(libs.coroutines.android)
    implementation(libs.androidx.activity.ktx)
    implementation(libs.androidx.appcompat)
    implementation(libs.androidx.constraintlayout)
    implementation(libs.androidx.core.ktx)
    implementation(libs.material)
    testImplementation(libs.junit)
    androidTestImplementation(libs.androidx.espresso.core)
    androidTestImplementation(libs.androidx.junit)
}
