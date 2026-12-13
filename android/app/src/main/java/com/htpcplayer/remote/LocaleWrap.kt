package com.htpcplayer.remote

import android.content.Context
import android.content.res.Configuration
import java.util.Locale

/** The app in the language chosen in its settings ("" = the phone's). */
object LocaleWrap {
    fun language(context: Context): String =
        context.getSharedPreferences("remote", Context.MODE_PRIVATE).getString("language", "") ?: ""

    fun wrap(context: Context): Context {
        val lang = language(context)
        if (lang.isEmpty()) return context
        val config = Configuration(context.resources.configuration)
        config.setLocale(Locale.forLanguageTag(lang))
        return context.createConfigurationContext(config)
    }
}
