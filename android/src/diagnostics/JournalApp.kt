package app.relativeproxy

import android.app.Application
import android.os.Build
import java.io.File

internal lateinit var journal: EventJournal
    private set

class JournalApp : Application() {
    override fun onCreate() {
        super.onCreate()
        journal = EventJournal(File(noBackupFilesDir, "logs"))
        val version = packageManager.getPackageInfo(packageName, 0).versionName
        journal.info(
            "AppStart",
            "platform=android api=${Build.VERSION.SDK_INT} version=$version engine=1.14.10",
        )
    }
}
