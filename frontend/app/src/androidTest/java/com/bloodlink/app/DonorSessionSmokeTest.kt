package com.bloodlink.app

import android.os.SystemClock
import android.view.View
import android.widget.EditText
import android.widget.TextView
import androidx.test.ext.junit.rules.ActivityScenarioRule
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import org.junit.Assume.assumeTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

@RunWith(AndroidJUnit4::class)
class DonorSessionSmokeTest {
    @get:Rule val rule = ActivityScenarioRule(MainActivity::class.java)

    @Test
    fun donorCanSignInOpenInboxAndSignOut() {
        val arguments = InstrumentationRegistry.getArguments()
        val email = arguments.getString("bloodlinkSmokeEmail").orEmpty()
        val password = arguments.getString("bloodlinkSmokePassword").orEmpty()
        assumeTrue("Use a temporary donor account on the debug backend.", email.isNotBlank() && password.isNotBlank())

        awaitTitle("Sign in to BloodLink")
        eventually("Sign-in form ready") { activity ->
            val button = activity.findViewById<View>(R.id.submit_auth)
            if (!button.isShown || !button.isEnabled) return@eventually false
            activity.findViewById<EditText>(R.id.email).setText(email)
            activity.findViewById<EditText>(R.id.password).setText(password)
            button.performClick()
        }
        awaitTitle("Welcome, Android Smoke")
        clickWhenEnabled(R.id.nav_profile)
        awaitTitle("Donor profile")
        pressBack()
        clickWhenEnabled(R.id.nav_activity)
        awaitTitle("Invitations and pledges")
        pressBack()
        clickWhenEnabled(R.id.nav_inbox)
        awaitTitle("Notifications")
        pressBack()

        rule.scenario.recreate()
        awaitTitle("Welcome, Android Smoke")
        clickWhenEnabled(R.id.nav_profile)
        awaitTitle("Donor profile")
        clickWhenEnabled(R.id.logout)
        awaitTitle("Sign in to BloodLink")
    }

    private fun pressBack() = rule.scenario.onActivity { it.onBackPressedDispatcher.onBackPressed() }

    private fun awaitTitle(title: String) = eventually("Screen: $title") { activity ->
        activity.findViewById<TextView>(R.id.page_title).text.toString() == title
    }

    private fun clickWhenEnabled(id: Int) = eventually("Enabled control: $id") { activity ->
        activity.findViewById<View>(id)?.let { it.isShown && it.isEnabled && it.performClick() } == true
    }

    private fun eventually(description: String, check: (MainActivity) -> Boolean) {
        val deadline = SystemClock.elapsedRealtime() + 20_000
        var lastMessage = ""
        var lastTitle = ""
        do {
            var passed = false
            rule.scenario.onActivity { activity ->
                passed = check(activity)
                lastMessage = activity.findViewById<TextView>(R.id.message).text.toString()
                lastTitle = activity.findViewById<TextView>(R.id.page_title).text.toString()
            }
            if (passed) return
            SystemClock.sleep(250)
        } while (SystemClock.elapsedRealtime() < deadline)
        throw AssertionError("$description timed out. Last screen: $lastTitle. App message: $lastMessage")
    }
}
