# Keep game data models and OpenGL renderer classes clean for reflection/serialization if needed
-keep class com.xconflict.game.model.** { *; }
-dontwarn kotlin.annotations.jvm.**
