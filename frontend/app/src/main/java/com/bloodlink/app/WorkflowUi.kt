package com.bloodlink.app

import android.app.DatePickerDialog
import android.content.DialogInterface
import android.app.TimePickerDialog
import android.os.Bundle
import android.text.InputType
import android.widget.ArrayAdapter
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import androidx.core.view.isVisible
import com.bloodlink.app.data.*
import com.bloodlink.app.databinding.WorkflowPanelBinding
import com.google.android.material.bottomsheet.BottomSheetDialog
import com.google.android.material.button.MaterialButton
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.tabs.TabLayout
import com.google.android.material.textfield.MaterialAutoCompleteTextView
import com.google.android.material.textfield.TextInputEditText
import com.google.android.material.textfield.TextInputLayout
import java.time.Instant
import java.time.LocalDate
import java.time.LocalDateTime
import java.time.LocalTime
import java.time.ZoneId
import java.time.ZonedDateTime
import java.time.format.DateTimeFormatter
import java.time.format.FormatStyle

internal data class WorkflowCard(
    val title: String,
    val body: String,
    val badge: String? = null,
    val firstAction: Pair<String, () -> Unit>? = null,
    val secondAction: Pair<String, () -> Unit>? = null,
    val secondaryBadge: String? = null,
    val request: RequestInfo? = null,
)

internal class WorkflowUi(
    private val activity: MainActivity,
    private val binding: WorkflowPanelBinding,
    private val model: DonorViewModel,
) {
    private var groups = emptyList<BloodGroup>()
    private var displayedPage: Page? = null
    private var hospitalId: Long? = null
    private var proposing = false
    private var operationTabs = emptyList<OperationsTab>()
    private var renderingTabs = false
    private var catalog = emptyList<CityOption>()
    private val topics = linkedMapOf(
        "Preparing to donate" to "DonorEligibility",
        "No donor response" to "NoDonorResponse",
        "Tracking a request" to "RequestTracking",
        "Confirming a donation" to "DonationConfirmation",
    )

    init {
        binding.requestUrgency.adapter = adapter(listOf("Normal", "Urgent", "Critical"))
        binding.guidanceTopic.adapter = adapter(topics.keys.toList())
        binding.requestHospital.setOnClickListener {
            val hospitals = model.state.value.workflows.hospitals
            val labels = hospitals.map { "${it.name} · ${it.area}, ${it.city}" }
            activity.searchOptions("Verified hospitals", "Search by name, city or area", labels) { index ->
                hospitalId = hospitals[index].id
                proposing = false
                render(model.state.value)
            }
        }
        binding.proposeHospital.setOnClickListener {
            proposing = !proposing
            if (proposing) hospitalId = null
            render(model.state.value)
        }
        binding.operationsTab.addOnTabSelectedListener(object : TabLayout.OnTabSelectedListener {
            override fun onTabSelected(tab: TabLayout.Tab) {
                if (!renderingTabs) operationTabs.getOrNull(tab.position)?.let(model::chooseOperations)
            }
            override fun onTabUnselected(tab: TabLayout.Tab) = Unit
            override fun onTabReselected(tab: TabLayout.Tab) = Unit
        })
        binding.requestDeadline.setOnClickListener { pickDeadline() }
        binding.submitRequest.setOnClickListener { submit() }
        binding.findMatches.setOnClickListener { model.findMatches() }
        binding.suggestPriority.setOnClickListener { model.suggestPriority() }
        binding.recordExternal.setOnClickListener { externalUnits() }
        binding.cancelRequest.setOnClickListener {
            confirm("Cancel this blood request?", "Open pledges will be released. Confirmed donations stay in history.", "Cancel request") {
                model.cancelTrackedRequest()
            }
        }
        binding.loadGuidance.setOnClickListener {
            topics[binding.guidanceTopic.selectedItem.toString()]?.let(model::getGuidance)
        }
    }

    fun saveState(out: Bundle) {
        out.putLong("verifiedHospital", hospitalId ?: 0)
        out.putBoolean("proposingHospital", proposing)
    }

    fun restoreState(saved: Bundle?) {
        if (saved == null || model.state.value.page != Page.CreateRequest) return
        displayedPage = Page.CreateRequest
        hospitalId = saved.getLong("verifiedHospital").takeIf { it > 0 }
        proposing = saved.getBoolean("proposingHospital")
    }

    fun render(state: ScreenState) = with(binding) {
        val workflow = state.workflows
        root.isVisible = state.page in setOf(Page.CreateRequest, Page.Tracker, Page.Operations, Page.Guidance)
        newRequestForm.isVisible = state.page == Page.CreateRequest
        trackerActions.isVisible = state.page == Page.Tracker && workflow.tracker != null
        operationsActions.isVisible = state.page == Page.Operations
        guidanceActions.isVisible = state.page == Page.Guidance

        if (state.page == Page.CreateRequest) {
            if (displayedPage != Page.CreateRequest) {
                hospitalId = null
                proposing = false
                requestBloodGroup.setSelection(0)
                requestUrgency.setSelection(0)
                listOf(requestUnits, hospitalName, hospitalCity, hospitalArea, requestContact, requestNotes)
                    .forEach { it.text?.clear() }
            }
            if (groups != state.groups || requestBloodGroup.adapter == null) {
                groups = state.groups
                requestBloodGroup.adapter = adapter(listOf("Choose blood group") + groups.map(BloodGroup::label))
            }
            if (catalog != state.cities) {
                catalog = state.cities
                hospitalCity.setAdapter(activity.dropdownAdapter(catalog.map { it.name }))
            }
            requestHospital.text = workflow.hospitals.firstOrNull { it.id == hospitalId }?.name ?: "Choose verified hospital"
            manualHospital.isVisible = proposing
            proposeHospital.text = if (proposing) "Cancel hospital proposal" else "Propose a hospital"
            hospitalLocationStatus.text = if (state.draftLocation == null)
                "An approximate location is available for cities in the directory." else "Current location captured."
            requestDeadline.text = workflow.requiredBy?.let { dateTime(it.toString()) } ?: "Choose required-by date and time"
        }
        val tracker = workflow.tracker
        findMatches.isVisible = tracker?.canMatch == true
        recordExternal.isVisible = tracker?.canRecordExternal == true
        cancelRequest.isVisible = tracker?.canCancel == true
        renderOperationsTabs(state)
        listOf(submitRequest, requestDeadline, findMatches, recordExternal, suggestPriority, cancelRequest,
            operationsTab, loadGuidance, requestHospital, proposeHospital, hospitalGps).forEach { it.isEnabled = !state.busy }
        submitRequest.isEnabled = !state.busy && groups.isNotEmpty()
        displayedPage = state.page
    }

    private fun renderOperationsTabs(state: ScreenState) = with(binding.operationsTab) {
        renderingTabs = true
        val tabs = OperationsTab.entries.filter { it != OperationsTab.Directory || state.workflows.access?.isAdmin == true }
        if (tabs != operationTabs) {
            operationTabs = tabs
            removeAllTabs()
            tabs.forEach { tab ->
                addTab(newTab().setText(when (tab) {
                    OperationsTab.Reviews -> "Verification queue"
                    OperationsTab.Pledges -> "Pending donations"
                    OperationsTab.Audit -> "Audit log"
                    OperationsTab.Directory -> "Hospitals & staff"
                }))
            }
        }
        getTabAt(tabs.indexOf(state.workflows.tab))?.select()
        renderingTabs = false
    }

    fun cards(state: ScreenState): List<WorkflowCard> = when (state.page) {
        Page.Requests -> state.workflows.requests.map(::requestCard)
            .ifEmpty { empty(state, "No blood requests", "Requests you create will appear here.") }
        Page.Tracker -> trackerCards(state)
        Page.Operations -> operationsCards(state)
        Page.AdminFacility -> staffCards(state)
        Page.Guidance -> state.workflows.guidance?.let {
            listOf(WorkflowCard("Guidance", it.guidance, sourceLabel(it.source)))
        } ?: empty(state, "Choose a topic", "Learn how to use BloodLink and prepare for a conversation with your hospital or blood bank.")
        else -> emptyList()
    }

    fun requestCard(item: RequestInfo) = WorkflowCard(
        item.hospitalName ?: "Blood request",
        listOfNotNull(locationLabel(item.hospitalArea, item.hospitalCity), "Needed by ${dateTime(item.requiredByUtc)}",
            label(item.status)).joinToString("\n"),
        label(item.urgency), "Open tracker" to { model.openTracker(item.id) },
        secondaryBadge = item.bloodGroupCode, request = item,
    )

    private fun trackerCards(state: ScreenState): List<WorkflowCard> {
        val workflow = state.workflows
        val tracker = workflow.tracker ?: return empty(state, "Tracker unavailable", "Refresh to load the latest request.")
        val request = tracker.request
        return buildList {
            add(requestCard(request).copy(firstAction = null, body = listOfNotNull(
                locationLabel(tracker.hospital.area, tracker.hospital.city),
                "Needed by ${dateTime(request.requiredByUtc)}",
                "${label(request.status)} · ${label(tracker.verificationStatus)}",
                tracker.verificationReason,
            ).joinToString("\n")))
            add(WorkflowCard("Donor activity", listOfNotNull(
                tracker.eligibleMatches?.let { "Eligible matches · $it" },
                "Invited · ${tracker.invited}     Active pledges · ${tracker.activePledges}",
                "Confirmed · ${tracker.confirmedUnits}     External · ${request.externalUnitsConfirmed}",
            ).joinToString("\n")))
            workflow.triage?.let { add(WorkflowCard("Suggested review priority", label(it.suggestedPriority), sourceLabel(it.source))) }
            workflow.matches.forEach { match ->
                add(WorkflowCard("Eligible donor", distanceText(match.distanceBand),
                    firstAction = "Invite donor" to { model.inviteMatch(match.donorReference) }))
            }
            tracker.responses.forEach { response ->
                val body = response.reservationExpiresAtUtc?.takeIf { response.status == "Accepted" }
                    ?.let { "Reservation ends ${dateTime(it)}" } ?: response.confirmedBy ?: label(response.status)
                add(WorkflowCard("Donor response", body, label(response.status),
                    if (response.canConfirm) "Confirm donation" to { confirmPledge(request.id, response.donorId) } else null))
            }
        }
    }

    private fun operationsCards(state: ScreenState): List<WorkflowCard> = when (state.workflows.tab) {
        OperationsTab.Reviews -> state.workflows.reviews.map { review ->
            WorkflowCard(review.hospitalName, listOfNotNull(locationLabel(review.area, review.city),
                if (review.requestId == null) "Hospital proposal" else "Request review",
                review.requiredByUtc?.let { "Needed by ${dateTime(it)}" }).joinToString("\n"),
                review.urgency?.let(::label), "Inspect evidence" to { inspect(review) },
                secondaryBadge = review.bloodGroupCode)
        }.ifEmpty { empty(state, "No pending reviews", "New reviews for your hospitals will appear here.") }
        OperationsTab.Pledges -> state.workflows.pledges.map { pledge ->
            WorkflowCard(pledge.hospitalName,
                pledge.reservationExpiresAtUtc?.let { "Reserved until ${dateTime(it)}" }.orEmpty(),
                "Accepted", "Confirm donation" to { confirmPledge(pledge.requestId, pledge.donorId) })
        }.ifEmpty { empty(state, "No pledges to confirm", "Accepted pledges for your hospitals will appear here.") }
        OperationsTab.Audit -> state.workflows.audit.map { event ->
            val description = when (event.action) {
                "RequestCreated" -> "A requester submitted a blood request."
                "HospitalVerified" -> "An administrator approved a hospital."
                "HospitalRejected" -> "An administrator rejected a hospital proposal."
                "RequestVerified" -> "A reviewer approved a request for matching."
                "RequestRejected" -> "A reviewer rejected a blood request."
                "DonorsInvited" -> "The requester invited eligible donors."
                "DonorAccepted" -> "A donor reserved one unit."
                "DonorDeclined" -> "A donor declined the invitation."
                "PledgeWithdrawn" -> "A donor withdrew their pledge and released the unit."
                "DonationConfirmed" -> "A collected unit was confirmed."
                "ExternalUnitsConfirmed" -> "The requester recorded externally arranged units."
                "ReservationExpired" -> "A pledge expired and released its unit."
                "RequestExpired" -> "A request closed after its deadline."
                "RequestCancelled" -> "The requester cancelled the request."
                else -> label(event.action)
            }
            WorkflowCard(description, dateTime(event.occurredAtUtc))
        }.ifEmpty { empty(state, "No activity yet", "Decisions and updates will appear here.") }
        OperationsTab.Directory -> listOf(WorkflowCard("Verified hospitals", "Add facilities or manage verifier assignments.",
            firstAction = "Add verified hospital" to { editHospital(null) })) +
            state.workflows.hospitals.map { hospital ->
                WorkflowCard(hospital.name, "${hospital.area}, ${hospital.city}", "Verified",
                    "Manage staff" to { model.openFacility(hospital) }, "Edit hospital" to { editHospital(hospital) })
            }
    }

    private fun staffCards(state: ScreenState): List<WorkflowCard> {
        val workflow = state.workflows
        val facility = workflow.facility ?: return emptyList()
        val staff = workflow.staff
        return buildList {
            add(WorkflowCard(facility.name, "${staff.size} assigned verifiers",
                firstAction = "Search users" to { findStaff() }, secondAction = "Edit hospital" to { editHospital(facility) }))
            staff.forEach { user ->
                add(WorkflowCard(user.displayName, user.email, "Verifier",
                    "Remove assignment" to {
                        confirm("Remove verifier?", "${user.displayName} will lose access to reviews for this hospital.", "Remove") {
                            model.changeAssignment(user.id, false)
                        }
                    }))
            }
            workflow.userQuery?.let {
                val available = workflow.users.filter { user -> staff.none { it.id == user.id } }
                if (available.isEmpty()) add(WorkflowCard("No matching users to assign", "Search by name or email."))
                available.forEach { user ->
                    add(WorkflowCard(user.displayName, user.email, firstAction = "Assign verifier" to {
                        model.changeAssignment(user.id, true)
                    }))
                }
            }
        }
    }

    private fun inspect(review: VerificationItem) {
        val sheet = BottomSheetDialog(activity)
        val content = column()
        content.addView(TextView(activity).apply {
            setTextAppearance(com.google.android.material.R.style.TextAppearance_Material3_TitleLarge)
            text = review.hospitalName
        })
        content.addView(TextView(activity).apply {
            text = listOfNotNull(
                locationLabel(review.area, review.city),
                if (review.requestId == null) "Hospital proposal · Admin review" else "Verified hospital · Request review",
                "Submitted ${dateTime(review.createdAtUtc)}",
                review.bloodGroupCode?.let { "Blood group · $it" },
                review.units?.let { "Units requested · $it" },
                review.urgency?.let { "Urgency · $it" },
                review.requiredByUtc?.let { "Needed by ${dateTime(it)}" },
                "Contact · ${review.contact ?: "Unavailable"}",
                "Notes · ${review.notes ?: "None provided"}",
            ).joinToString("\n\n")
        })
        content.addView(MaterialButton(activity).apply {
            text = "Approve"
            setOnClickListener { sheet.dismiss(); model.decideReview(review.verificationId, true, null) }
        })
        content.addView(MaterialButton(activity, null, com.google.android.material.R.attr.materialButtonOutlinedStyle).apply {
            text = "Reject"
            setOnClickListener { sheet.dismiss(); reject(review.verificationId) }
        })
        sheet.setContentView(ScrollView(activity).apply { addView(content) })
        sheet.show()
    }

    private fun findStaff() {
        val content = column()
        val query = content.addField("Name or email", model.state.value.workflows.userQuery.orEmpty())
        val dialog = MaterialAlertDialogBuilder(activity).setTitle("Search users").setView(content)
            .setNegativeButton("Cancel", null).setPositiveButton("Search", null).create()
        dialog.setOnShowListener {
            dialog.getButton(DialogInterface.BUTTON_POSITIVE).setOnClickListener {
                val value = query.text.toString().trim()
                if (fieldValid(query, value.length in 1..100, "Enter a name or email.")) {
                    dialog.dismiss()
                    model.searchUsers(value)
                }
            }
        }
        dialog.show()
    }

    private fun editHospital(hospital: Hospital?) {
        val content = column()
        val name = content.addField("Hospital name", hospital?.name.orEmpty())
        val city = content.addField("City", hospital?.city.orEmpty(), model.state.value.cities.map { it.name })
        val area = content.addField("Area or landmark", hospital?.area.orEmpty())
        val dialog = MaterialAlertDialogBuilder(activity).setTitle(if (hospital == null) "Add verified hospital" else "Edit verified hospital")
            .setView(ScrollView(activity).apply { addView(content) })
            .setNegativeButton("Cancel", null).setPositiveButton("Save", null).create()
        dialog.setOnShowListener {
            dialog.getButton(DialogInterface.BUTTON_POSITIVE).setOnClickListener {
                val nameValue = name.text.toString().trim()
                val cityValue = city.text.toString().trim()
                val areaValue = area.text.toString().trim()
                val valid = fieldValid(name, nameValue.length in 1..160, "Enter a hospital name.") and
                    fieldValid(city, cityValue.length in 1..100, "Enter the city.") and
                    fieldValid(area, areaValue.length in 1..120, "Enter an area or landmark.")
                if (valid) {
                    dialog.dismiss()
                    model.saveHospital(hospital?.id, DirectoryHospital(nameValue, cityValue, areaValue))
                }
            }
        }
        dialog.show()
    }

    private fun column() = LinearLayout(activity).apply {
        orientation = LinearLayout.VERTICAL
        val margin = (24 * resources.displayMetrics.density).toInt()
        setPadding(margin, margin, margin, margin)
    }

    private fun LinearLayout.addField(label: String, value: String, choices: List<String> = emptyList()): EditText {
        val input = if (choices.isEmpty()) TextInputEditText(activity) else MaterialAutoCompleteTextView(activity).apply {
            threshold = 1
            setAdapter(activity.dropdownAdapter(choices))
        }
        input.setSingleLine(true)
        input.setText(value)
        addView(TextInputLayout(activity).apply { hint = label; addView(input) })
        return input
    }

    private fun submit() = with(binding) {
        val units = requestUnits.text.toString().toIntOrNull()
        val contact = requestContact.text.toString().trim()
        val notes = requestNotes.text.toString().trim()
        val valid = fieldValid(requestUnits, units != null && units in 1..100, "Enter 1–100 units.") and
            fieldValid(requestContact, contact.length in 1..120, "Enter a contact for verification.") and
            fieldValid(requestNotes, notes.length <= 1000, "Use at most 1,000 characters.")
        if (!valid) return
        val manual = if (proposing) {
            val name = hospitalName.text.toString().trim()
            val city = hospitalCity.text.toString().trim()
            val area = hospitalArea.text.toString().trim()
            val validHospital = fieldValid(hospitalName, name.length in 1..160, "Enter the hospital name.") and
                fieldValid(hospitalCity, city.length in 1..100, "Enter the hospital city.") and
                fieldValid(hospitalArea, area.length in 1..120, "Enter an area or landmark.")
            if (!validHospital) return
            val gps = model.state.value.draftLocation
            NewHospital(name, city, area, gps?.first, gps?.second)
        } else null
        model.submitRequest(hospitalId, manual, groups.getOrNull(requestBloodGroup.selectedItemPosition - 1)?.id ?: 0,
            units ?: 0, requestUrgency.selectedItem.toString(), contact, notes.ifBlank { null })
    }

    private fun pickDeadline() {
        val zone = ZoneId.systemDefault()
        val current = model.state.value.workflows.requiredBy?.atZone(zone) ?: ZonedDateTime.now(zone).plusHours(1)
        DatePickerDialog(activity, { _, year, month, day ->
            TimePickerDialog(activity, { _, hour, minute ->
                model.updateDeadline(LocalDateTime.of(LocalDate.of(year, month + 1, day), LocalTime.of(hour, minute))
                    .atZone(zone).toInstant())
            }, current.hour, current.minute, android.text.format.DateFormat.is24HourFormat(activity)).show()
        }, current.year, current.monthValue - 1, current.dayOfMonth).apply {
            datePicker.minDate = System.currentTimeMillis() - 1_000
        }.show()
    }

    private fun externalUnits() {
        val tracker = model.state.value.workflows.tracker ?: return
        val input = EditText(activity).apply {
            inputType = InputType.TYPE_CLASS_NUMBER
            setText(tracker.request.externalUnitsConfirmed.toString())
        }
        MaterialAlertDialogBuilder(activity).setTitle("Total externally arranged units")
            .setMessage("Enter the total number arranged outside BloodLink.")
            .setView(input).setNegativeButton("Back", null)
            .setPositiveButton("Save") { _, _ ->
                val total = input.text.toString().toIntOrNull()
                if (total == null || total !in tracker.request.externalUnitsConfirmed..tracker.request.unitsRequested) {
                    model.message("Enter a valid total within the request’s required units.")
                } else model.updateExternal(total)
            }.show()
    }

    private fun reject(id: Long) {
        val input = EditText(activity).apply {
            hint = "Reason shown to requester"
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_CAP_SENTENCES
        }
        MaterialAlertDialogBuilder(activity).setTitle("Reject verification").setView(input)
            .setNegativeButton("Back", null).setPositiveButton("Reject") { _, _ ->
                val reason = input.text.toString().trim()
                if (reason.length !in 1..500) model.message("Enter a rejection reason of up to 500 characters.")
                else model.decideReview(id, false, reason)
            }.show()
    }

    private fun confirmPledge(request: Long, donor: Long) = confirm("Confirm completed donation?",
        "Proceed once the hospital or blood bank has confirmed collection. This will record the donation.",
        "Confirm donation") { model.confirmDonation(request, donor) }

    private fun confirm(title: String, text: String, label: String, action: () -> Unit) {
        MaterialAlertDialogBuilder(activity).setTitle(title).setMessage(text)
            .setNegativeButton("Back", null).setPositiveButton(label) { _, _ -> action() }.show()
    }


    private fun adapter(items: List<String>) = ArrayAdapter(activity, android.R.layout.simple_spinner_item, items)
        .apply { setDropDownViewResource(android.R.layout.simple_spinner_dropdown_item) }

    private fun empty(state: ScreenState, title: String, text: String) =
        if (state.busy) emptyList() else listOf(WorkflowCard(title, text))

    private fun sourceLabel(source: String) = if (source == "Gemini") "AI-assisted" else "BloodLink guidance"

    companion object {
        fun label(value: String) = value.replace(Regex("(?<=[a-z])(?=[A-Z])"), " ")
        fun distanceText(value: String) = when (value) {
            "Under5Km" -> "Under 5 km"
            "5To15Km" -> "5–15 km"
            "15To30Km" -> "15–30 km"
            "30To100Km" -> "30–100 km"
            "Over100Km" -> "Over 100 km"
            else -> "Unavailable"
        }
        fun dateTime(value: String) = runCatching {
            DateTimeFormatter.ofLocalizedDateTime(FormatStyle.MEDIUM, FormatStyle.SHORT)
                .withZone(ZoneId.systemDefault()).format(Instant.parse(value))
        }.getOrDefault(value)
    }
}
