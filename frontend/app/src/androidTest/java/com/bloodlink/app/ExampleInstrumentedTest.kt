package com.bloodlink.app

import android.view.View
import android.widget.TextView
import androidx.appcompat.app.AppCompatDelegate
import androidx.test.core.app.ActivityScenario
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import com.google.android.material.card.MaterialCardView
import com.google.android.material.color.MaterialColors
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith

@RunWith(AndroidJUnit4::class)
class ExampleInstrumentedTest {
    @Test
    fun useAppContext() {
        val context = InstrumentationRegistry.getInstrumentation().targetContext
        assertEquals(BuildConfig.APPLICATION_ID, context.packageName)
    }

    @Test
    fun authUsesLightMaterialTheme() {
        checkAuthTheme(AppCompatDelegate.MODE_NIGHT_NO, 0xFFA51F37.toInt())
    }

    @Test
    fun authUsesDarkMaterialTheme() {
        checkAuthTheme(AppCompatDelegate.MODE_NIGHT_YES, 0xFFFFB2B8.toInt())
    }

    private fun checkAuthTheme(mode: Int, primary: Int) {
        val instrumentation = InstrumentationRegistry.getInstrumentation()
        val previous = AppCompatDelegate.getDefaultNightMode()
        instrumentation.runOnMainSync { AppCompatDelegate.setDefaultNightMode(mode) }
        try {
            ActivityScenario.launch(MainActivity::class.java).use { scenario ->
                scenario.onActivity { activity ->
                    val panel = activity.findViewById<MaterialCardView>(R.id.auth_panel)
                    val title = activity.findViewById<TextView>(R.id.page_title)
                    val themePrimary = MaterialColors.getColor(panel, com.google.android.material.R.attr.colorPrimary)
                    assertEquals(primary, themePrimary)
                    assertTrue(panel.isShown)
                    assertEquals("Sign in to BloodLink", title.text.toString())
                    assertTrue(activity.findViewById<View>(R.id.switch_auth).performClick())
                }
                instrumentation.waitForIdleSync()
                scenario.onActivity { activity ->
                    assertEquals("Create an account", activity.findViewById<TextView>(R.id.page_title).text.toString())
                    assertTrue(activity.findViewById<View>(R.id.name_container).isShown)
                }
            }
        } finally {
            instrumentation.runOnMainSync { AppCompatDelegate.setDefaultNightMode(previous) }
        }
    }
}
