# Keep game data models and OpenGL renderer classes clean for reflection/serialization if needed
-keep class com.voidforge.game.model.** { *; }
-dontwarn kotlin.annotations.jvm.**
