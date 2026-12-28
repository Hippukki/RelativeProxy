# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

# Сохраняем понятные имена в диагностике. GoMobile вызывает Java-классы по имени через JNI.
-dontobfuscate
-keep class go.** { *; }
-keep class io.nekohasekai.libbox.** { *; }

# ViewModelProvider находит конструктор модели по типам параметров.
-keepclassmembers class app.relativeproxy.Client {
    public <init>(android.app.Application, androidx.lifecycle.SavedStateHandle);
}
