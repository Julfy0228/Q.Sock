plugins { id("com.android.library") version "9.2.1" }
android { namespace = "org.qsock.livekit"; compileSdk = 36
    defaultConfig { minSdk = 24 }
}
dependencies {
    implementation("io.livekit:livekit-android:2.28.2")
    implementation("io.github.webrtc-sdk:android:144.7559.15")
}
dependencies { implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.10.2") }
tasks.register("listRuntime") {
    doLast { configurations.getByName("debugRuntimeClasspath").resolvedConfiguration.resolvedArtifacts.forEach { println("RUNTIME: ${it.moduleVersion.id} ${it.file}") } }
}

tasks.register<Sync>("exportAndroidDependencies") {
    dependsOn("assembleDebug")
    val artifacts = configurations.getByName("debugRuntimeClasspath").resolvedConfiguration.resolvedArtifacts
    from(artifacts.filter {
        val group = it.moduleVersion.id.group
        val name = it.name
        !group.startsWith("androidx.") && group != "org.jetbrains.kotlin" && group != "org.jetbrains" &&
        !(group == "org.jetbrains.kotlinx" && (name.startsWith("kotlinx-coroutines-") || name.startsWith("kotlinx-serialization-core"))) &&
        !(group == "com.google.guava" && name == "listenablefuture")
    }.map { it.file })
    from(layout.buildDirectory.file("outputs/aar/qsock-livekit-debug.aar"))
    into(layout.buildDirectory.dir("qsock-runtime"))
}
