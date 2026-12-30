plugins {
    java
    id("org.jetbrains.intellij.platform") version "2.20.1"
}
group = "org.agentgrid"
version = "0.1.0"
repositories { mavenCentral(); intellijPlatform { defaultRepositories() } }
dependencies {
    intellijPlatform { intellijIdeaCommunity("2024.3"); pluginVerifier() }
    implementation("com.google.code.gson:gson:2.15.0")
}
java { toolchain { languageVersion = JavaLanguageVersion.of(21) } }
intellijPlatform { pluginConfiguration { ideaVersion { sinceBuild = "243"; untilBuild = "243.*" } } }
