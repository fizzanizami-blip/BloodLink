package com.bloodlink.app

import android.os.SystemClock
import android.view.View
import android.view.ViewGroup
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
class RequesterWorkflowSmokeTest {
    @get:Rule val rule = ActivityScenarioRule(MainActivity::class.java)

    @Test
    fun requesterCanOpenPendingTrackerAndAskForGuidance() {
        val arguments = InstrumentationRegistry.getArguments()
        val email = arguments.getString("bloodlinkSmokeEmail").orEmpty()
        val password = arguments.getString("bloodlinkSmokePassword").orEmpty()
        val requestId = arguments.getString("bloodlinkSmokeRequestId").orEmpty()
        assumeTrue("Provide a temporary requester and pending request.", email.isNotBlank() && password.isNotBlank() && requestId.isNotBlank())

        title("Sign in to BloodLink")
        rule.scenario.onActivity { activity ->
            activity.findViewById<EditText>(R.id.email).setText(email)
            activity.findViewById<EditText>(R.id.password).setText(password)
        }
        click(R.id.submit_auth)
        title("Welcome, Requester Smoke")
        click(R.id.open_create_request)
        title("Create a blood request")
        eventually("Hospital input appears") { it.findViewById<View>(R.id.request_hospital).isShown }
        pressBack()
        title("Welcome, Requester Smoke")
        click(R.id.nav_activity)
        title("My blood requests")
        eventually("Pending request can be opened from the list") { activity ->
            val row = activity.findViewById<ViewGroup>(R.id.rows).findViewWithTag<View>(requestId.toLong())
            row?.findViewById<View>(R.id.primary_action)?.let { it.isShown && it.isEnabled && it.performClick() } == true
        }
        title("Request tracker")
        eventually("Pending verification is visible in the tracker") { activity ->
            val rows = texts(activity.findViewById(R.id.rows)).toList()
            rows.any { it.contains("Pending") } && rows.any { it.contains("Active pledges · 0") } &&
                !activity.findViewById<View>(R.id.find_matches).isShown
        }
        pressBack()
        pressBack()
        click(R.id.nav_profile)
        click(R.id.open_guidance)
        title("BloodLink Guidance")
        click(R.id.load_guidance)
        eventually("Safe guidance is visible") { activity ->
            texts(activity.findViewById(R.id.rows)).any { it.contains("hospital or blood bank") }
        }
        pressBack()
        click(R.id.logout)
        title("Sign in to BloodLink")
    }

    private fun pressBack() = rule.scenario.onActivity { it.onBackPressedDispatcher.onBackPressed() }

    private fun title(value: String) = eventually("Screen: $value") { activity ->
        activity.findViewById<TextView>(R.id.page_title).text.toString() == value
    }

    private fun click(id: Int) = eventually("Enabled control: $id") { activity ->
        activity.findViewById<View>(id)?.let { it.isShown && it.isEnabled && it.performClick() } == true
    }

    private fun texts(view: View): Sequence<String> = sequence {
        if (view is TextView && view.isShown) yield(view.text.toString())
        if (view is ViewGroup) for (index in 0 until view.childCount) yieldAll(texts(view.getChildAt(index)))
    }

    private fun eventually(description: String, check: (MainActivity) -> Boolean) {
        val deadline = SystemClock.elapsedRealtime() + 25_000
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
