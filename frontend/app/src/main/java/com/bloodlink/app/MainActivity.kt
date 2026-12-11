package com.bloodlink.app

import android.Manifest
import android.content.ActivityNotFoundException
import android.content.Intent
import android.content.res.ColorStateList
import android.content.pm.PackageManager
import android.location.Location
import android.location.LocationManager
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.CancellationSignal
import android.provider.Settings
import android.widget.ArrayAdapter
import android.view.ViewGroup
import androidx.core.widget.doAfterTextChanged
import com.google.android.material.chip.Chip
import com.google.android.material.datepicker.CalendarConstraints
import com.google.android.material.datepicker.DateValidatorPointBackward
import com.google.android.material.datepicker.MaterialDatePicker
import com.google.android.material.tabs.TabLayout
import com.google.android.material.textfield.TextInputLayout
import java.time.LocalDate
import java.time.ZoneOffset
import android.widget.TextView
import androidx.activity.OnBackPressedCallback
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.ActivityResultLauncher
import androidx.activity.result.contract.ActivityResultContracts
import androidx.appcompat.app.AppCompatActivity
import androidx.core.content.ContextCompat
import androidx.core.location.LocationManagerCompat
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.isVisible
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.ViewModelProvider
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import com.bloodlink.app.data.BloodGroup
import com.bloodlink.app.data.DonorProfile
import com.bloodlink.app.data.DonorRequest
import com.bloodlink.app.databinding.ActivityMainBinding
import com.bloodlink.app.databinding.DonorRowBinding
import com.google.android.material.color.MaterialColors
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withTimeoutOrNull
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.time.format.FormatStyle
import kotlin.coroutines.resume

class MainActivity : AppCompatActivity() {
    private lateinit var binding: ActivityMainBinding
    private lateinit var model: DonorViewModel
    private lateinit var workflowUi: WorkflowUi
    private var renderedPage: Page? = null
    private var renderedProfile: DonorProfile? = null
    private var displayedGroups: List<BloodGroup> = emptyList()
    private var rendering = false
    private val activityPages = mutableListOf<Page>()
    private var activityPage = Page.Invitations
    private var renderedRows: ScreenState? = null
    private var lastCatalog = emptyList<com.bloodlink.app.data.CityOption>()
    private var locationJob: Job? = null
    private val permissionHistory by lazy { getPreferences(MODE_PRIVATE) }

    private val requestLocalNetwork: ActivityResultLauncher<String> = registerForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        if (granted) submitAuth()
        else model.message("Allow nearby-device access in Settings to reach the local development server.")
    }

    private val requestLocation = registerForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) {
        if (hasLocationPermission()) captureLocation()
        else if (!shouldShowRequestPermissionRationale(Manifest.permission.ACCESS_COARSE_LOCATION) &&
            !shouldShowRequestPermissionRationale(Manifest.permission.ACCESS_FINE_LOCATION)) offerSettings()
        else model.message("Location permission was declined. You can still save your city and area.")
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        binding = ActivityMainBinding.inflate(layoutInflater)
        setContentView(binding.root)
        model = ViewModelProvider(this)[DonorViewModel::class.java]
        workflowUi = WorkflowUi(this, binding.workflow, model)
        workflowUi.restoreState(savedInstanceState)
        ViewCompat.setOnApplyWindowInsetsListener(binding.root) { view, insets ->
            val bars = insets.getInsets(WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout())
            val keyboard = insets.getInsets(WindowInsetsCompat.Type.ime())
            view.setPadding(bars.left, bars.top, bars.right, maxOf(bars.bottom, keyboard.bottom))
            insets
        }
        activityPage = savedInstanceState?.getString("activityPage")?.let(Page::valueOf) ?: Page.Invitations
        bindActions()
        lifecycleScope.launch {
            repeatOnLifecycle(Lifecycle.State.STARTED) {
                model.state.collect(::render)
            }
        }
    }

    override fun onSaveInstanceState(outState: Bundle) {
        outState.putString("activityPage", activityPage.name)
        workflowUi.saveState(outState)
        super.onSaveInstanceState(outState)
    }

    override fun onStart() {
        super.onStart()
        model.setForeground(true)
    }

    override fun onStop() {
        model.setForeground(false)
        locationJob?.cancel()
        super.onStop()
    }

    private fun buildNavigation() = with(binding) {
        val menu = bottomNav.menu
        menu.add(0, R.id.nav_home, 0, "Home").setIcon(android.R.drawable.ic_menu_view)
        menu.add(0, R.id.nav_activity, 1, "Activity").setIcon(android.R.drawable.ic_menu_recent_history)
        menu.add(0, R.id.nav_inbox, 2, "Inbox").setIcon(android.R.drawable.ic_dialog_email)
        menu.add(0, R.id.nav_operations, 3, "Operations").setIcon(android.R.drawable.ic_menu_manage)
        menu.add(0, R.id.nav_profile, 4, "Profile").setIcon(android.R.drawable.ic_menu_myplaces)
        bottomNav.setOnItemSelectedListener { item ->
            if (rendering) return@setOnItemSelectedListener true
            if (model.state.value.busy) return@setOnItemSelectedListener false
            val page = when (item.itemId) {
                R.id.nav_home -> Page.Home
                R.id.nav_activity -> activityPages.firstOrNull { it == activityPage } ?: activityPages.firstOrNull()
                R.id.nav_inbox -> Page.Inbox
                R.id.nav_operations -> Page.Operations
                R.id.nav_profile -> Page.Profile
                else -> null
            }
            if (page == null) return@setOnItemSelectedListener false
            model.selectTab(page)
            true
        }
        bottomNav.setOnItemReselectedListener { item ->
            if (!rendering && !model.state.value.busy) {
                val page = when (item.itemId) {
                    R.id.nav_activity -> activityPage
                    R.id.nav_operations -> Page.Operations
                    R.id.nav_profile -> Page.Profile
                    else -> model.state.value.page
                }
                model.selectTab(page)
            }
        }
        toolbar.menu.add(0, 10, 0, "Refresh")
        toolbar.setOnMenuItemClickListener { model.reload(); true }
        activityTabs.addOnTabSelectedListener(object : TabLayout.OnTabSelectedListener {
            override fun onTabSelected(tab: TabLayout.Tab) {
                if (!rendering) activityPages.getOrNull(tab.position)?.let { model.selectTab(it) }
            }
            override fun onTabUnselected(tab: TabLayout.Tab) = Unit
            override fun onTabReselected(tab: TabLayout.Tab) = Unit
        })
        listOf("All", "Unread", "High priority").forEachIndexed { index, title ->
            inboxFilters.addView(Chip(this@MainActivity).apply {
                id = 200 + index
                text = title
                isCheckable = true
                setOnClickListener { model.filterInbox(InboxFilter.entries[index]) }
            })
        }
    }

    private fun renderNavigation(state: ScreenState, donor: Boolean, requester: Boolean) = with(binding) {
        val pages = buildList {
            if (requester) add(Page.Requests)
            if (donor) { add(Page.Invitations); add(Page.History) }
        }
        if (pages != activityPages) {
            activityPages.clear()
            activityPages.addAll(pages)
            activityTabs.removeAllTabs()
            pages.forEach { page ->
                activityTabs.addTab(activityTabs.newTab().setText(when (page) {
                    Page.Invitations -> "Invitations & pledges"
                    Page.History -> "Donation history"
                    else -> "My blood requests"
                }))
            }
        }
        if (state.page in pages) {
            activityPage = state.page
            activityTabs.getTabAt(pages.indexOf(state.page))?.select()
        }
        activityTabs.isVisible = pages.size > 1 && state.page in pages
        bottomNav.menu.findItem(R.id.nav_activity).isVisible = pages.isNotEmpty()
        bottomNav.menu.findItem(R.id.nav_operations).isVisible = state.workflows.access?.available == true
        bottomNav.isVisible = state.account != null
        val currentTab = when (state.page) {
            Page.Requests, Page.History, Page.Invitations, Page.Tracker, Page.Detail, Page.CreateRequest -> R.id.nav_activity
            Page.Inbox -> R.id.nav_inbox
            Page.Operations, Page.AdminFacility -> R.id.nav_operations
            Page.Profile, Page.Guidance -> R.id.nav_profile
            else -> R.id.nav_home
        }
        if (bottomNav.menu.findItem(currentTab).isVisible) bottomNav.selectedItemId = currentTab
        bottomNav.getOrCreateBadge(R.id.nav_inbox).apply {
            number = state.unreadCount
            isVisible = state.unreadCount > 0
        }
    }

    private fun readiness(state: ScreenState): String {
        val profile = state.profile ?: return "Set up your donor profile to start receiving invitations."
        val eligibility = when {
            profile.daysRemaining > 0 -> "${profile.daysRemaining} days until eligible · ${profile.nextEligibleDateUtc?.let(::dateTime).orEmpty()}"
            profile.isEligibleToDonate -> "Eligible to donate"
            else -> "Review your birth date and eligibility in Profile."
        }
        return "Donor readiness\n$eligibility"
    }

    private fun updateAreas() = with(binding) {
        val selected = lastCatalog.firstOrNull { it.name.equals(city.text.toString().trim(), true) }
        area.setAdapter(dropdownAdapter(selected?.areas.orEmpty()))
    }

    private fun updateCoverage() = with(binding) {
        val location = listOf(area.text.toString().trim(), city.text.toString().trim()).filter(String::isNotBlank).joinToString(", ")
        radiusPreview.text = "Search radius · ${radius.value.toInt()} km\n" +
            if (location.isBlank()) "Choose a city and area to preview coverage." else "Matches within this distance of $location."
    }

    private fun profileDatePicker(field: android.widget.EditText, label: String, tag: String) {
        supportFragmentManager.setFragmentResultListener(tag, this) { _, result ->
            field.setText(result.getString("date"))
        }
        fun attach(picker: MaterialDatePicker<Long>) {
            picker.addOnPositiveButtonClickListener { millis ->
                val date = Instant.ofEpochMilli(millis).atOffset(ZoneOffset.UTC).toLocalDate()
                supportFragmentManager.setFragmentResult(tag, Bundle().apply { putString("date", date.toString()) })
            }
        }
        @Suppress("UNCHECKED_CAST")
        (supportFragmentManager.findFragmentByTag(tag) as? MaterialDatePicker<Long>)?.let(::attach)
        field.setOnClickListener {
            if (supportFragmentManager.findFragmentByTag(tag) != null) return@setOnClickListener
            val today = LocalDate.now(ZoneOffset.ofHours(5))
            val max = if (field == binding.birthDate) today.minusYears(18) else today
            val maxMillis = max.atStartOfDay(ZoneOffset.UTC).toInstant().toEpochMilli()
            val date = runCatching { LocalDate.parse(field.text.toString()) }.getOrDefault(max)
            val picker = MaterialDatePicker.Builder.datePicker().setTitleText(label)
                .setSelection(date.atStartOfDay(ZoneOffset.UTC).toInstant().toEpochMilli())
                .setCalendarConstraints(CalendarConstraints.Builder()
                    .setEnd(maxMillis).setValidator(DateValidatorPointBackward.before(maxMillis)).build())
                .build()
            attach(picker)
            picker.show(supportFragmentManager, tag)
        }
    }

    private fun confirmWithdrawal(id: Long) {
        MaterialAlertDialogBuilder(this).setTitle("Withdraw this pledge?")
            .setMessage("The reserved unit will become available and the requester will be notified.")
            .setNegativeButton("Keep pledge", null)
            .setPositiveButton("Withdraw") { _, _ -> model.withdraw(id) }.show()
    }

    private fun bindActions() = with(binding) {
        roleSelector.adapter = spinnerAdapter(listOf("Donor", "Requester"))
        donorRole.setOnClickListener { roleSelector.setSelection(0) }
        requesterRole.setOnClickListener { roleSelector.setSelection(1) }
        switchAuth.setOnClickListener {
            model.go(if (model.state.value.page == Page.Register) Page.Login else Page.Register)
        }
        submitAuth.setOnClickListener { submitAuth() }
        liveNotice.setOnClickListener { model.go(Page.Inbox) }
        openCreateRequest.setOnClickListener { model.go(Page.CreateRequest) }
        openGuidance.setOnClickListener { model.go(Page.Guidance) }
        openMaps.setOnClickListener {
            model.state.value.detail?.request?.id?.let { id -> model.directions(id, ::openHospitalDirections) }
        }
        withdrawPledge.setOnClickListener { model.state.value.detail?.request?.id?.let(::confirmWithdrawal) }
        workflow.hospitalGps.setOnClickListener { requestLocationPermission() }
        profileDatePicker(birthDate, "Birth date", "birth-date")
        profileDatePicker(donationDate, "Last donation date", "donation-date")
        radius.addOnChangeListener { _, _, _ -> updateCoverage() }
        city.doAfterTextChanged { updateAreas(); updateCoverage() }
        area.doAfterTextChanged { updateCoverage() }
        clearDonationDate.setOnClickListener { donationDate.text?.clear() }
        buildNavigation()
        markAllRead.setOnClickListener { model.markAllRead() }
        logout.setOnClickListener { model.logout() }
        available.setOnCheckedChangeListener { _, enabled -> if (!rendering) model.availability(enabled) }
        captureLocation.setOnClickListener { requestLocationPermission() }
        saveProfile.setOnClickListener { saveDonorProfile() }
        accept.setOnClickListener { model.respond(true) }
        decline.setOnClickListener { model.respond(false) }
        loadMore.setOnClickListener { model.reload(more = true) }
        toolbar.setNavigationOnClickListener { goBack() }
        onBackPressedDispatcher.addCallback(this@MainActivity, object : OnBackPressedCallback(true) {
            override fun handleOnBackPressed() {
                if (model.state.value.page in listOf(Page.Login, Page.Home)) finish() else goBack()
            }
        })
    }

    private fun submitAuth(): Unit = with(binding) {
        val permission = "android.permission.ACCESS_LOCAL_NETWORK"
        val developmentHost = Uri.parse(BuildConfig.API_BASE_URL).host in setOf("10.0.2.2", "127.0.0.1", "localhost")
        if (BuildConfig.DEBUG && Build.VERSION.SDK_INT >= 37 && developmentHost &&
            ContextCompat.checkSelfPermission(this@MainActivity, permission) != PackageManager.PERMISSION_GRANTED) {
            if (permissionHistory.getBoolean("local_network_requested", false) &&
                !shouldShowRequestPermissionRationale(permission)) {
                MaterialAlertDialogBuilder(this@MainActivity).setTitle("Allow local network access")
                    .setMessage("The debug build needs local network access to reach the BloodLink development server.")
                    .setNegativeButton("Not now", null).setPositiveButton("Open settings") { _, _ -> openAppSettings() }.show()
            } else {
                permissionHistory.edit().putBoolean("local_network_requested", true).apply()
                requestLocalNetwork.launch(permission)
            }
        } else if (model.state.value.page == Page.Register) {
            val valid = fieldValid(email, android.util.Patterns.EMAIL_ADDRESS.matcher(email.text.toString().trim()).matches(), "Enter a valid email.") and
                fieldValid(name, name.text.toString().isNotBlank(), "Enter your name.") and
                fieldValid(password, password.text.toString().length in 12..128, "Use 12–128 characters.")
            if (!valid) return@with
            model.register(email.text.toString(), name.text.toString(), password.text.toString(), roleSelector.selectedItem.toString())
        } else {
            model.login(email.text.toString(), password.text.toString())
        }
    }

    private fun render(state: ScreenState) = with(binding) {
        rendering = true
        try {
            val changedPage = renderedPage != state.page
            if (changedPage) {
                if (renderedPage == Page.Login || renderedPage == Page.Register) password.text?.clear()
                if (state.page == Page.Login && renderedPage != Page.Register) {
                    email.text?.clear()
                    name.text?.clear()
                }
                root.scrollTo(0, 0)
            }
            pageTitle.text = when (state.page) {
                Page.Login -> "Sign in to BloodLink"
                Page.Register -> "Create an account"
                Page.Home -> "Welcome, ${state.account?.displayName.orEmpty()}"
                Page.Profile -> "Donor profile"
                Page.Invitations -> "Invitations and pledges"
                Page.Detail -> "Blood request"
                Page.Inbox -> "Notifications"
                Page.History -> "Donation history"
                Page.Requests -> "My blood requests"
                Page.CreateRequest -> "Create a blood request"
                Page.Tracker -> "Request tracker"
                Page.Operations -> "Verification and audit"
                Page.Guidance -> "BloodLink Guidance"
                Page.AdminFacility -> "Hospital staff"
            }
            val isDonor = "Donor" in state.account?.roles.orEmpty()
            val isRequester = "Requester" in state.account?.roles.orEmpty()
            val summary = when (state.page) {
                Page.Login -> "Find your requests and keep track of your donations."
                Page.Home -> if (isDonor && state.profile == null && !state.busy)
                    "Set up your donor profile to start receiving invitations." else null
                Page.Profile -> "Choose how far you can travel and whether to share your location for matching."
                Page.CreateRequest -> "Enter the request and hospital details for review."
                Page.Tracker -> "Follow verification and the units arranged for this request."
                else -> null
            }
            toolbar.title = if (state.account == null) getString(R.string.app_name) else pageTitle.text
            toolbar.navigationIcon = if (state.page in setOf(Page.Register, Page.Detail, Page.Tracker, Page.CreateRequest, Page.Guidance, Page.AdminFacility))
                ContextCompat.getDrawable(this@MainActivity, androidx.appcompat.R.drawable.abc_ic_ab_back_material) else null
            toolbar.navigationContentDescription = "Back"
            toolbar.menu.findItem(10).isVisible = state.account != null
            toolbar.menu.findItem(10).isEnabled = !state.busy
            pageTitle.isVisible = state.account == null
            brand.isVisible = state.account == null
            if (changedPage) contentScroll.scrollTo(0, 0)
            pageSummary.text = summary
            pageSummary.isVisible = summary != null
            progress.isVisible = state.busy
            message.text = state.message
            message.isVisible = state.message != null
            val auth = state.page == Page.Login || state.page == Page.Register
            val register = state.page == Page.Register
            authPanel.isVisible = auth
            nameContainer.isVisible = register
            roleSelector.isVisible = register
            roleSelectorLabel.isVisible = register
            roleDescriptions.isVisible = register
            renderNavigation(state, isDonor, isRequester)
            submitAuth.text = if (register) "Create account" else "Sign in"
            switchAuth.text = if (register) "Already have an account? Sign in" else "Create an account"
            homePanel.isVisible = state.page == Page.Home
            available.isVisible = isDonor && state.profile != null
            available.isChecked = state.profile?.isAvailable == true
            val bloodGroup = state.groups.firstOrNull { it.id == state.profile?.bloodGroupId }?.label
            readinessGroup.isVisible = isDonor && bloodGroup != null
            readinessGroup.text = bloodGroup
            donorReadiness.isVisible = isDonor
            donorReadiness.text = readiness(state)
            openCreateRequest.isVisible = isRequester
            homePanel.isVisible = state.page == Page.Home && (isDonor || isRequester)
            profileActions.isVisible = state.page == Page.Profile
            profilePanel.isVisible = state.page == Page.Profile && isDonor
            inboxFilters.isVisible = state.page == Page.Inbox
            markAllRead.isVisible = state.page == Page.Inbox && state.unreadCount > 0
            markAllRead.isEnabled = !state.busy
            if (state.page == Page.Inbox) inboxFilters.check(200 + state.inboxFilter.ordinal)
            resultsPanel.isVisible = state.page in listOf(Page.Invitations, Page.Inbox, Page.History,
                Page.Requests, Page.Tracker, Page.Operations, Page.Guidance, Page.Home, Page.AdminFacility)
            workflowUi.render(state)
            detailPanel.isVisible = state.page == Page.Detail
            liveNotice.isVisible = state.notice != null && state.account != null && state.page != Page.Inbox
            liveNotice.text = if (state.notice?.type == "RequestInvited") "New invitation · Open notifications" else "New update · Open notifications"
            loadMore.isVisible = state.hasMore && resultsPanel.isVisible && state.page != Page.Home

            if (state.page == Page.Profile && isDonor) renderProfile(state, changedPage)
            val rowState = state.copy(message = null, notice = null, draftLocation = null, unreadCount = 0)
            if (resultsPanel.isVisible && rowState != renderedRows) {
                renderRows(state)
                renderedRows = rowState
            }
            if (detailPanel.isVisible) renderDetail(state)

            listOf(submitAuth, switchAuth, logout, captureLocation, saveProfile, accept, decline,
                loadMore, liveNotice, available, openCreateRequest, openGuidance, openMaps, withdrawPledge)
                .forEach { it.isEnabled = !state.busy }
            saveProfile.isEnabled = !state.busy && state.groups.isNotEmpty()
            available.isEnabled = !state.busy && (state.profile?.isAvailable == true ||
                state.profile?.let { it.wantsRequestAlerts && it.hasSavedLocation } == true)
            renderedPage = state.page
        } finally {
            rendering = false
        }
    }

    private fun renderProfile(state: ScreenState, changedPage: Boolean) = with(binding) {
        if (displayedGroups != state.groups) {
            displayedGroups = state.groups
            bloodGroup.adapter = spinnerAdapter(listOf("Select blood group") + displayedGroups.map(BloodGroup::label))
        }
        if (lastCatalog != state.cities) {
            lastCatalog = state.cities
            city.setAdapter(dropdownAdapter(state.cities.map { it.name }))
            updateAreas()
        }
        val profile = state.profile
        if (changedPage || profile != renderedProfile) {
            bloodGroup.setSelection(displayedGroups.indexOfFirst { it.id == profile?.bloodGroupId } + 1)
            birthDate.setText(profile?.birthDate.orEmpty())
            city.setText(profile?.city.orEmpty())
            area.setText(profile?.area.orEmpty())
            radius.value = profile?.preferredRadiusKm?.toFloat()?.coerceIn(1f, 100f) ?: 15f
            donationDate.setText(profile?.lastReportedDonationDate.orEmpty())
            profileAvailable.isChecked = profile?.isAvailable == true
            requestAlerts.isChecked = profile?.wantsRequestAlerts ?: true
            shareLocation.isChecked = profile == null || profile.locationConsentAtUtc != null || state.draftLocation != null
            renderedProfile = profile
        }
        updateCoverage()
        if (state.draftLocation != null) shareLocation.isChecked = true
        locationStatus.text = when {
            state.draftLocation != null -> "Location captured · Save to apply"
            profile?.hasSavedLocation == true -> "Saved location available"
            else -> "City and area can provide an approximate location."
        }
    }

    private fun saveDonorProfile() = with(binding) {
        val state = model.state.value
        val saved = state.profile
        val consent = shareLocation.isChecked
        val cityName = city.text.toString().trim()
        val areaName = area.text.toString().trim()
        val birth = runCatching { LocalDate.parse(birthDate.text.toString()) }.getOrNull()
        val today = LocalDate.now(ZoneOffset.ofHours(5))
        if (!fieldValid(city, cityName.isNotBlank(), "Enter a city.") or
            !fieldValid(area, areaName.isNotBlank(), "Enter an area.") or
            !fieldValid(birthDate, birth != null && birth <= today.minusYears(18) && birth > today.minusYears(66),
                "Choose a birth date for age 18–65.")) return
        if (profileAvailable.isChecked && (!consent || !requestAlerts.isChecked)) {
            model.message("Enable invitations and location sharing to become available.")
            return
        }
        val sameArea = saved?.city.equals(cityName, true) && saved?.area.equals(areaName, true)
        model.saveProfile(DonorProfile(
            bloodGroupId = displayedGroups.getOrNull(bloodGroup.selectedItemPosition - 1)?.id ?: 0,
            birthDate = birthDate.text.toString().trim(),
            city = city.text.toString().trim(),
            area = area.text.toString().trim(),
            preferredRadiusKm = radius.value.toInt(),
            isAvailable = profileAvailable.isChecked,
            wantsRequestAlerts = requestAlerts.isChecked,
            lastReportedDonationDate = donationDate.text.toString().trim().ifEmpty { null },
            latitude = if (consent) state.draftLocation?.first ?: saved?.latitude?.takeIf { sameArea } else null,
            longitude = if (consent) state.draftLocation?.second ?: saved?.longitude?.takeIf { sameArea } else null,
            locationConsent = consent,
        ))
    }

    private fun renderRows(state: ScreenState) = with(binding) {
        rows.removeAllViews()
        val donor = "Donor" in state.account?.roles.orEmpty()
        val requester = "Requester" in state.account?.roles.orEmpty()
        fun card(item: WorkflowCard) = addRow(item.title, item.body, item.firstAction, item.secondAction,
            !state.busy, item.badge, item.secondaryBadge, item.request)
        when (state.page) {
            Page.Home -> {
                val profile = state.profile
                if (donor && (profile?.hasSavedLocation != true || !profile.wantsRequestAlerts)) {
                    addRow("Get ready to donate", "Save your details and location, then enable invitations.",
                        "Edit donor profile" to { model.selectTab(Page.Profile) }, enabled = !state.busy)
                }
                state.activePledge?.takeIf(::canOpenMaps)?.let { pledge ->
                    val id = pledge.request.id
                    addRow(pledge.hospital?.name ?: "Blood request",
                        "Reserved until ${pledge.reservationExpiresAtUtc?.let(::dateTime).orEmpty()}",
                        "Open in Maps" to { model.directions(id, ::openHospitalDirections) },
                        "Withdraw pledge" to { confirmWithdrawal(id) }, !state.busy, "Accepted", pledge.request.bloodGroupCode)
                }
                if (requester) {
                    val active = state.workflows.requests.firstOrNull { it.status !in setOf("Fulfilled", "Cancelled", "Expired") }
                    if (active != null) card(workflowUi.requestCard(active))
                    else if (!state.busy) addRow("No active blood requests", "Submit a request for hospital review.")
                }
                if (!donor && !requester && state.workflows.access?.available == true) {
                    addRow("Hospital operations", "Review evidence and confirm collected donations.",
                        "Open operations" to { model.selectTab(Page.Operations) }, enabled = !state.busy)
                }
            }
            Page.Invitations -> {
                if (state.invitations.isEmpty() && !state.busy) addRow("No invitations yet", "New requests will appear here when you’re invited.")
                state.invitations.sortedByDescending { it.status == "Accepted" }.forEach { invitation ->
                    val body = listOfNotNull(locationLabel(invitation.hospitalArea, invitation.hospitalCity),
                        invitation.distanceBand?.let(WorkflowUi::distanceText),
                        "${invitation.unitsFulfilled} of ${invitation.unitsRequested} units",
                        invitation.reservationExpiresAtUtc?.takeIf { invitation.status == "Accepted" }
                            ?.let { "Reserved until ${dateTime(it)}" }).joinToString("\n")
                    addRow(invitation.hospitalName ?: "Blood request", body,
                        "View invitation" to { model.openRequest(invitation.requestId) },
                        enabled = !state.busy, badge = statusLabel(invitation.status), secondaryBadge = invitation.bloodGroupCode)
                }
            }
            Page.Inbox -> {
                if (state.inbox.isEmpty() && !state.busy) addRow("No notifications", "Updates matching this filter will appear here.")
                state.inbox.forEach { entry ->
                    val notice = entry.notification
                    val body = listOfNotNull(statusLabel(notice.type), locationLabel(notice.hospitalArea, notice.hospitalCity),
                        dateTime(notice.occurredAtUtc)).joinToString("\n")
                    addRow(notice.hospitalName ?: "Blood request", body, "Open update" to { model.openNotice(entry) },
                        enabled = !state.busy, badge = notice.urgency?.let(::statusLabel),
                        secondaryBadge = if (entry.readAtUtc == null) "Unread" else notice.bloodGroupCode)
                }
            }
            Page.History -> {
                if (state.history.isEmpty() && !state.busy) addRow("No confirmed donations", "Your donations will appear here after confirmation.")
                state.history.forEach { donation ->
                    addRow(donation.hospitalName ?: "Blood donation",
                        listOfNotNull(locationLabel(donation.hospitalArea, donation.hospitalCity),
                            "${donation.units} unit · ${dateTime(donation.donatedAtUtc)}",
                            donation.distanceBand?.let { "${WorkflowUi.distanceText(it)} from saved location" },
                            donation.confirmedBy).joinToString("\n"), badge = "Confirmed", secondaryBadge = donation.bloodGroupCode)
                }
            }
            Page.Requests, Page.Tracker, Page.Operations, Page.Guidance, Page.AdminFacility ->
                workflowUi.cards(state).forEach(::card)
            else -> Unit
        }
    }

    private fun renderDetail(state: ScreenState) = with(binding) {
        val detail = state.detail
        if (detail == null) {
            requestFacts.text = if (state.busy) "" else "Request details are unavailable."
            accept.isVisible = false
            decline.isVisible = false
            openMaps.isVisible = false
            withdrawPledge.isVisible = false
            detailBloodBadge.isVisible = false
            detailResponseBadge.isVisible = false
            return
        }
        val request = detail.request
        val group = request.bloodGroupCode ?: state.groups.firstOrNull { it.id == request.bloodGroupId }?.label ?: "Unavailable"
        detailBloodBadge.isVisible = group != "Unavailable"
        detailBloodBadge.text = "Blood group $group"
        val responseStatus = detail.responseStatus?.let(::statusLabel)
        detailResponseBadge.isVisible = responseStatus != null
        detailResponseBadge.text = responseStatus
        tintStatusPill(detailResponseBadge, responseStatus)
        requestFacts.text = listOfNotNull(
            detail.hospital?.name ?: "Hospital #${request.hospitalId}",
            detail.hospital?.let { "${it.area}, ${it.city}" },
            detail.distanceBand?.let { "Approximate distance: ${WorkflowUi.distanceText(it)}" }
                ?: "Approximate distance unavailable",
            "${request.unitsFulfilled} of ${request.unitsRequested} units secured",
            "Urgency: ${statusLabel(request.urgency)}",
            "Needed by: ${dateTime(request.requiredByUtc)}",
            "Request: ${statusLabel(request.status)}",
            detail.reservationExpiresAtUtc?.takeIf { detail.responseStatus == "Accepted" }?.let { "Reserved until: ${dateTime(it)}" },
            "The hospital or blood bank confirms compatibility and eligibility.",
        ).joinToString("\n\n")
        val canRespond = detail.canRespond && isRequestOpen(detail, Instant.now())
        accept.isVisible = canRespond
        decline.isVisible = canRespond
        openMaps.isVisible = canOpenMaps(detail)
        withdrawPledge.isVisible = openMaps.isVisible
    }

    private fun addRow(title: String, body: String, primary: Pair<String, () -> Unit>? = null,
        secondary: Pair<String, () -> Unit>? = null, enabled: Boolean = true, badge: String? = null,
        secondaryBadge: String? = null, request: com.bloodlink.app.data.RequestInfo? = null) {
        val row = DonorRowBinding.inflate(layoutInflater, binding.rows, false)
        row.itemTitle.text = title
        row.itemBody.text = body
        row.itemBadge.isVisible = badge != null
        row.itemBadge.text = if (badge in setOf("Critical", "Urgent", "Normal")) badge?.uppercase() else badge
        row.itemSecondaryBadge.isVisible = secondaryBadge != null
        row.itemSecondaryBadge.text = secondaryBadge
        tintStatusPill(row.itemBadge, badge)
        row.itemSecondaryBadge.setTypeface(null, android.graphics.Typeface.BOLD)
        row.stageStatus.isVisible = request != null
        row.unitProgress.isVisible = request != null
        request?.let {
            row.root.tag = it.id
            val stage = when {
                it.status == "Fulfilled" -> 3
                it.verificationStatus == "Verified" -> 2
                it.isHospitalVerified -> 1
                else -> 0
            }
            val labels = listOf("Hospital review", "Request review", "Matching", "Fulfilled")
            row.stageStatus.text = "${it.unitsFulfilled} of ${it.unitsRequested} units\n" +
                labels.mapIndexed { index, name -> if (index < stage || it.status == "Fulfilled") "✓ $name" else if (index == stage) "● $name" else "○ $name" }
                    .joinToString("  →  ")
            row.unitProgress.max = it.unitsRequested.coerceAtLeast(1)
            row.unitProgress.progress = it.unitsFulfilled
            row.unitProgress.contentDescription = "${it.unitsFulfilled} of ${it.unitsRequested} units"
        }
        row.primaryAction.isVisible = primary != null
        row.secondaryAction.isVisible = secondary != null
        primary?.let { (label, action) ->
            row.primaryAction.text = label
            row.primaryAction.isEnabled = enabled
            row.primaryAction.setOnClickListener { action() }
        }
        secondary?.let { (label, action) ->
            row.secondaryAction.text = label
            row.secondaryAction.isEnabled = enabled
            row.secondaryAction.setOnClickListener { action() }
        }
        binding.rows.addView(row.root)
    }

    private fun goBack() {
        model.back()
    }

    private fun tintStatusPill(view: TextView, badge: String?) {
        val (container, foreground) = when (badge) {
            "Critical", "Rejected", "Cancelled", "Expired", "Released", "Declined" -> com.google.android.material.R.attr.colorErrorContainer to
                com.google.android.material.R.attr.colorOnErrorContainer
            "Urgent", "Pending", "Facility review" -> com.google.android.material.R.attr.colorSecondaryContainer to
                com.google.android.material.R.attr.colorOnSecondaryContainer
            "Accepted", "Completed", "Confirmed", "Verified", "Fulfilled" -> com.google.android.material.R.attr.colorTertiaryContainer to
                com.google.android.material.R.attr.colorOnTertiaryContainer
            else -> com.google.android.material.R.attr.colorPrimaryContainer to com.google.android.material.R.attr.colorOnPrimaryContainer
        }
        view.backgroundTintList = ColorStateList.valueOf(MaterialColors.getColor(view, container))
        view.setTextColor(MaterialColors.getColor(view, foreground))
    }

    private fun isRequestOpen(detail: DonorRequest, now: Instant): Boolean =
        detail.request.status !in setOf("Fulfilled", "Cancelled", "Expired") &&
            isAfter(detail.request.requiredByUtc, now)

    private fun isAfter(value: String?, now: Instant): Boolean =
        value?.let { runCatching { Instant.parse(it).isAfter(now) }.getOrDefault(false) } == true

    private fun canOpenMaps(detail: DonorRequest): Boolean {
        val now = Instant.now()
        return detail.directions != null && detail.responseStatus == "Accepted" &&
            isRequestOpen(detail, now) && isAfter(detail.reservationExpiresAtUtc, now)
    }

    private fun openHospitalDirections(detail: DonorRequest) {
        val directions = detail.directions ?: return
        if (!canOpenMaps(detail)) {
            model.message("The pledge is no longer active. Refresh the request.")
            return
        }
        val point = "${directions.latitude},${directions.longitude}"
        val label = detail.hospital?.name ?: "Hospital"
        val geo = Uri.parse("geo:$point?q=${Uri.encode("$point ($label)")}")
        try {
            startActivity(Intent(Intent.ACTION_VIEW, geo))
        } catch (_: ActivityNotFoundException) {
            model.message("No Maps app is available on this device.")
        }
    }

    private fun requestLocationPermission() {
        when {
            hasLocationPermission() -> captureLocation()
            shouldShowRequestPermissionRationale(Manifest.permission.ACCESS_COARSE_LOCATION) ||
                shouldShowRequestPermissionRationale(Manifest.permission.ACCESS_FINE_LOCATION) ->
                MaterialAlertDialogBuilder(this).setTitle("Location for donor matching")
                    .setMessage("BloodLink uses a one-time location fix to match you with hospitals within your chosen radius.")
                    .setNegativeButton("Not now", null).setPositiveButton("Continue") { _, _ -> launchLocationRequest() }.show()
            permissionHistory.getBoolean("location_requested", false) -> offerSettings()
            else -> launchLocationRequest()
        }
    }

    private fun launchLocationRequest() {
        permissionHistory.edit().putBoolean("location_requested", true).apply()
        requestLocation.launch(arrayOf(Manifest.permission.ACCESS_FINE_LOCATION, Manifest.permission.ACCESS_COARSE_LOCATION))
    }

    private fun offerSettings() {
        MaterialAlertDialogBuilder(this).setTitle("Allow location in Settings")
            .setMessage("Enable location permission in Settings, then return here to capture it. You can also save without sharing location.")
            .setNegativeButton("Not now", null).setPositiveButton("Open settings") { _, _ ->
                openAppSettings()
            }.show()
    }

    private fun openAppSettings() {
        startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.fromParts("package", packageName, null)))
    }

    private fun captureLocation() {
        if (!hasLocationPermission() || locationJob?.isActive == true) return
        val manager = getSystemService(LocationManager::class.java)
        val fine = ContextCompat.checkSelfPermission(this, Manifest.permission.ACCESS_FINE_LOCATION) == PackageManager.PERMISSION_GRANTED
        val providers = if (fine) listOf(LocationManager.GPS_PROVIDER, LocationManager.NETWORK_PROVIDER)
            else listOf(LocationManager.NETWORK_PROVIDER)
        val target = model.state.value.page
        model.message("Finding your location…")
        locationJob = lifecycleScope.launch {
            try {
                var location: Location? = null
                for (provider in providers.filter(manager::isProviderEnabled)) {
                    location = withTimeoutOrNull(8_000) { currentLocation(manager, provider) }
                    if (location != null) break
                }
                if (location == null) model.message("Location unavailable. Check that location services are on and try again.")
                else if (model.state.value.page == target) model.location(location.latitude, location.longitude)
            } catch (_: SecurityException) {
                model.message("Location permission was removed. You can save your profile without location.")
            } catch (_: IllegalArgumentException) {
                model.message("No supported location provider is available.")
            }
        }
    }

    private suspend fun currentLocation(manager: LocationManager, provider: String): Location? =
        suspendCancellableCoroutine { continuation ->
            val cancellation = CancellationSignal()
            continuation.invokeOnCancellation { cancellation.cancel() }
            LocationManagerCompat.getCurrentLocation(manager, provider, cancellation,
                ContextCompat.getMainExecutor(this)) { result -> continuation.resume(result) }
        }

    private fun hasLocationPermission() = listOf(Manifest.permission.ACCESS_FINE_LOCATION, Manifest.permission.ACCESS_COARSE_LOCATION)
        .any { ContextCompat.checkSelfPermission(this, it) == PackageManager.PERMISSION_GRANTED }

    private fun spinnerAdapter(items: List<String>) = ArrayAdapter(this, android.R.layout.simple_spinner_item, items)
        .apply { setDropDownViewResource(android.R.layout.simple_spinner_dropdown_item) }

    private fun statusLabel(value: String) = value.replace(Regex("(?<=[a-z])(?=[A-Z])"), " ")
    private fun dateTime(value: String) = runCatching {
        DateTimeFormatter.ofLocalizedDateTime(FormatStyle.MEDIUM, FormatStyle.SHORT).withZone(ZoneId.systemDefault())
            .format(Instant.parse(value))
    }.getOrDefault(value)
}