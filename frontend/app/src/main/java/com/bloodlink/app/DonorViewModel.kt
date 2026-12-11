package com.bloodlink.app

import android.app.Application
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import com.bloodlink.app.data.*
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import retrofit2.HttpException
import java.time.LocalDate
import java.time.Instant
import java.util.UUID

internal enum class Page { Login, Register, Home, Profile, Invitations, Detail, Inbox, History, Requests, CreateRequest, Tracker, Operations, Guidance, AdminFacility }
internal enum class OperationsTab { Reviews, Pledges, Audit, Directory }
internal enum class InboxFilter { All, Unread, HighPriority }

internal data class WorkflowState(
    val access: OperationsAccess? = null,
    val requests: List<RequestInfo> = emptyList(),
    val hospitals: List<Hospital> = emptyList(),
    val tracker: RequestTracker? = null,
    val matches: List<DonorMatch> = emptyList(),
    val tab: OperationsTab = OperationsTab.Reviews,
    val reviews: List<VerificationItem> = emptyList(),
    val pledges: List<PendingDonation> = emptyList(),
    val audit: List<AuditEntry> = emptyList(),
    val guidance: GuidanceReply? = null,
    val triage: TriageReply? = null,
    val requiredBy: Instant? = null,
    val facility: Hospital? = null,
    val staff: List<DirectoryUser> = emptyList(),
    val users: List<DirectoryUser> = emptyList(),
    val userQuery: String? = null,
)

internal data class ScreenState(
    val page: Page = Page.Login,
    val busy: Boolean = false,
    val message: String? = null,
    val account: Account? = null,
    val profile: DonorProfile? = null,
    val groups: List<BloodGroup> = emptyList(),
    val cities: List<CityOption> = emptyList(),
    val activePledge: DonorRequest? = null,
    val inboxFilter: InboxFilter = InboxFilter.All,
    val unreadCount: Int = 0,
    val invitations: List<Invitation> = emptyList(),
    val inbox: List<InboxEntry> = emptyList(),
    val history: List<Donation> = emptyList(),
    val detail: DonorRequest? = null,
    val hasMore: Boolean = false,
    val notice: Notice? = null,
    val draftLocation: Pair<Double, Double>? = null,
    val workflows: WorkflowState = WorkflowState(),
)

internal class DonorViewModel(application: Application) : AndroidViewModel(application) {
    private val client = BloodLinkClient(application)
    private val api = client.api
    private val alerts = LiveAlerts(client)
    private val mutable = MutableStateFlow(ScreenState())
    val state = mutable.asStateFlow()
    private var liveJob: Job? = null
    private data class Destination(val page: Page, val request: Long?, val tracker: Long?)
    private val backStack = ArrayDeque<Destination>()
    private var selectedRequest: Long? = null
    private var selectedTracker: Long? = null
    private var currentDraftId = UUID.randomUUID().toString()
    private var pendingRequestRefresh: Page? = null
    private var foreground = false
    private var signingOut = false
    private var pendingInboxRefresh = false
    private val seenEvents = LinkedHashSet<Long>()

    init {
        if (client.sessionId.value != null) runTask { accountLoaded(api.account()) }
        viewModelScope.launch {
            client.sessionId.collect { session ->
                if (session == null) {
                    val wasSignedIn = mutable.value.account != null
                    liveJob?.cancel()
                    seenEvents.clear()
                    if (wasSignedIn && !signingOut) mutable.value = ScreenState(message = "Session ended. Please sign in again.")
                }
            }
        }
    }

    fun setForeground(value: Boolean) {
        foreground = value
        syncLive()
    }

    fun go(page: Page) = navigate(page)

    fun selectTab(page: Page) {
        if (mutable.value.busy || mutable.value.page == page) return
        backStack.clear()
        if (page != Page.Home) backStack.add(Destination(Page.Home, null, null))
        navigate(page, push = false)
    }

    fun back() {
        if (mutable.value.busy) return
        val previous = backStack.removeLastOrNull()
        if (previous == null) {
            if (mutable.value.page != Page.Home) go(Page.Home)
        } else {
            navigate(previous.page, previous.request, previous.tracker, push = false)
        }
    }

    private fun navigate(page: Page, request: Long? = null, tracker: Long? = null, push: Boolean = true) {
        val previous = mutable.value
        if (previous.busy || (previous.account == null && page !in listOf(Page.Login, Page.Register))) return
        if (page == previous.page && request == selectedRequest && tracker == selectedTracker) return
        if (push) backStack.add(Destination(previous.page, selectedRequest, selectedTracker))
        selectedRequest = request
        selectedTracker = tracker
        if (page == Page.CreateRequest) currentDraftId = UUID.randomUUID().toString()
        mutable.update { it.copy(page = page, message = null, hasMore = false, detail = null,
            draftLocation = null, notice = if (page == Page.Inbox) null else it.notice,
            workflows = it.workflows.copy(
                tracker = if (page == Page.Tracker) null else it.workflows.tracker,
                matches = if (page == Page.Tracker) emptyList() else it.workflows.matches,
                triage = if (page == Page.Tracker) null else it.workflows.triage,
                requiredBy = if (page == Page.CreateRequest) null else it.workflows.requiredBy,
            )) }
        reload()
    }

    fun login(email: String, password: String) {
        if (email.isBlank() || password.isEmpty()) { message("Enter your email and password."); return }
        runTask { accountLoaded(client.login(LoginInput(email.trim(), password))) }
    }

    fun register(email: String, name: String, password: String, role: String) {
        if (email.isBlank() || name.isBlank() || password.length !in 12..128) {
            message("Enter your name, email, and a password of 12–128 characters.")
            return
        }
        runTask {
            client.register(Registration(email.trim(), name.trim(), password, role))
            mutable.update { it.copy(page = Page.Login, message = "Account created. Sign in to continue.") }
        }
    }

    fun logout() = runTask {
        signingOut = true
        backStack.clear()
        try {
            val revoked = client.logout()
            mutable.value = ScreenState(message = if (revoked) "Signed out." else "Signed out on this device.")
        } finally {
            signingOut = false
        }
    }

    fun message(value: String) { mutable.update { it.copy(message = value) } }
    fun location(latitude: Double, longitude: Double) {
        mutable.update { it.copy(draftLocation = latitude to longitude, message = "Location captured. Save to share it.") }
    }

    fun saveProfile(profile: DonorProfile) {
        val birthDate = runCatching { LocalDate.parse(profile.birthDate) }.getOrNull()
        val lastDate = profile.lastReportedDonationDate?.let { runCatching { LocalDate.parse(it) }.getOrNull() }
        if (profile.bloodGroupId <= 0 || profile.city.isBlank() || profile.area.isBlank() ||
            profile.preferredRadiusKm !in 1..100 || birthDate == null || birthDate > LocalDate.now() ||
            (profile.lastReportedDonationDate != null && (lastDate == null || lastDate > LocalDate.now()))) {
            message("Check the blood group, dates, city, area, and radius.")
            return
        }
        runTask {
            val saved = api.saveProfile(profile)
            mutable.update { it.copy(profile = saved, message = "Donor profile saved.", draftLocation = null) }
        }
    }

    fun availability(available: Boolean) {
        val profile = mutable.value.profile ?: return
        runTask {
            val saved = api.saveProfile(profile.copy(isAvailable = available,
                locationConsent = profile.locationConsentAtUtc != null))
            mutable.update { it.copy(profile = saved, message = if (available) "You’re available to donate." else "Availability paused.") }
        }
    }

    fun openRequest(id: Long) = navigate(Page.Detail, request = id)

    fun withdraw(id: Long) = runTask {
        api.withdraw(id)
        if (mutable.value.page == Page.Detail) loadDetail(id) else loadPledge()
        message("Pledge withdrawn. The requester has been notified.")
    }

    fun directions(id: Long, open: (DonorRequest) -> Unit) = runTask {
        open(api.request(id))
    }

    fun respond(accept: Boolean) {
        val id = selectedRequest ?: return
        runTask {
            try {
                api.respond(id, DonorResponse(accept))
                loadDetail(id)
                message(if (accept) "Pledge accepted. Donation is recorded after confirmation." else "Invitation declined.")
            } catch (error: HttpException) {
                if (error.code() != 409) throw error
                loadDetail(id)
                message("This invitation is no longer available. The request may be filled or your pledge may have changed.")
            }
        }
    }

    fun openNotice(entry: InboxEntry) {
        val notice = entry.notification
        if (mutable.value.busy) return
        if (notice.destination == "Tracker") openTracker(notice.requestId) else openRequest(notice.requestId)
        if (entry.readAtUtc == null) viewModelScope.launch {
            try {
                api.markRead(notice.notificationId)
                loadUnreadCount()
            } catch (error: CancellationException) {
                throw error
            } catch (_: Exception) {
                message("Could not mark the notification read.")
            }
        }
    }

    fun markAllRead() = runTask {
        api.markAllRead()
        loadUnreadCount()
        loadInbox(false)
    }

    fun filterInbox(filter: InboxFilter) {
        if (mutable.value.busy || mutable.value.inboxFilter == filter) return
        mutable.update { it.copy(inboxFilter = filter, inbox = emptyList()) }
        reloadList(false)
    }

    private suspend fun loadUnreadCount() {
        val count = api.unreadCount().count
        mutable.update { it.copy(unreadCount = count) }
    }

    private suspend fun loadInbox(more: Boolean) {
        val snapshot = mutable.value
        val rows = api.notifications(if (more) snapshot.inbox.lastOrNull()?.notification?.notificationId else null,
            snapshot.inboxFilter == InboxFilter.Unread, "High".takeIf { snapshot.inboxFilter == InboxFilter.HighPriority })
        mutable.update { it.copy(inbox = ((if (more) it.inbox else emptyList()) + rows)
            .distinctBy { row -> row.notification.notificationId }, hasMore = rows.size == 25) }
    }

    fun reload(more: Boolean = false) {
        when (mutable.value.page) {
            Page.Profile -> if ("Donor" in mutable.value.account?.roles.orEmpty()) runTask { loadProfile() }
            Page.AdminFacility -> runTask { loadStaff() }
            Page.Home -> if (mutable.value.account != null) runTask { loadHome() }
            Page.Requests -> loadMyRequests(more)
            Page.CreateRequest -> loadRequestOptions()
            Page.Tracker -> refreshTracker()
            Page.Operations -> loadOperations(more)
            Page.Detail -> selectedRequest?.let { id -> runTask { loadDetail(id) } }
            else -> reloadList(more)
        }
    }

    private fun reloadList(more: Boolean, announce: Boolean = false) {
        val snapshot = mutable.value
        if (announce && snapshot.busy && snapshot.page in listOf(Page.Invitations, Page.Inbox)) {
            pendingInboxRefresh = true
            return
        }
        when (snapshot.page) {
            Page.Invitations -> runTask(clearMessage = !announce) {
                val rows = api.invitations(if (more) snapshot.invitations.lastOrNull()?.requestId else null)
                mutable.update { it.copy(invitations = ((if (more) it.invitations else emptyList()) + rows)
                    .distinctBy(Invitation::requestId), hasMore = rows.size == 25) }
            }
            Page.Inbox -> runTask(clearMessage = !announce) {
                loadInbox(more)
                loadUnreadCount()
            }
            Page.History -> runTask {
                val rows = api.donations(if (more) snapshot.history.lastOrNull()?.id else null)
                mutable.update { it.copy(history = ((if (more) it.history else emptyList()) + rows)
                    .distinctBy(Donation::id), hasMore = rows.size == 25) }
            }
            else -> Unit
        }
    }

    private suspend fun loadProfile() {
        val response = api.profile()
        if (!response.isSuccessful && response.code() != 404) {
            response.errorBody()?.close()
            throw HttpException(response)
        }
        response.errorBody()?.close()
        val groups = if (mutable.value.groups.isEmpty()) api.bloodGroups() else mutable.value.groups
        loadCities()
        mutable.update { it.copy(profile = response.body(), groups = groups) }
    }

    private suspend fun loadCities() {
        if (mutable.value.cities.isEmpty()) {
            val cities = api.locations()
            mutable.update { it.copy(cities = cities) }
        }
    }

    private suspend fun loadPledge() {
        val response = api.activePledge()
        if (!response.isSuccessful && response.code() != 404) {
            response.errorBody()?.close()
            throw HttpException(response)
        }
        response.errorBody()?.close()
        mutable.update { it.copy(activePledge = response.body()?.takeIf { pledge -> pledge.directions != null }) }
    }

    private suspend fun loadDetail(id: Long) {
        val detail = api.request(id)
        val groups = if (mutable.value.groups.isEmpty()) api.bloodGroups() else mutable.value.groups
        mutable.update { it.copy(detail = detail, groups = groups) }
    }

    private suspend fun accountLoaded(account: Account) {
        backStack.clear()
        mutable.update { it.copy(account = account, page = Page.Home) }
        try {
            loadHome()
        } finally {
            syncLive()
        }
    }

    private suspend fun loadHome() {
        val access = api.operationsAccess()
        updateWorkflow { it.copy(access = access) }
        val roles = mutable.value.account?.roles.orEmpty()
        if ("Donor" in roles) {
            loadProfile()
            loadPledge()
        }
        if ("Requester" in roles) readRequests(false)
        loadUnreadCount()
    }

    private fun syncLive() {
        if (!foreground || mutable.value.account == null) {
            liveJob?.cancel()
            liveJob = null
        } else if (liveJob?.isActive != true) {
            liveJob = viewModelScope.launch {
                alerts.listen(onConnected = { viewModelScope.launch { reconcileLive() } },
                    onNotice = { notice -> viewModelScope.launch {
                        if (seenEvents.add(notice.notificationId)) {
                            if (seenEvents.size > 128) seenEvents.remove(seenEvents.first())
                            mutable.update { it.copy(notice = notice) }
                            reconcileLive(notice)
                        }
                    } })
            }
        }
    }

    fun openTracker(id: Long) = navigate(Page.Tracker, tracker = id)

    fun updateDeadline(value: Instant) = updateWorkflow { it.copy(requiredBy = value) }

    fun submitRequest(hospitalId: Long?, facility: NewHospital?, groupId: Int, units: Int,
        urgency: String, contact: String, notes: String?) {
        val deadline = mutable.value.workflows.requiredBy
        if ((hospitalId == null) == (facility == null) || groupId <= 0 || units !in 1..100 ||
            contact.length !in 1..120 || (notes?.length ?: 0) > 1000 ||
            deadline == null || !deadline.isAfter(Instant.now())) {
            message("Select a hospital, blood group, units, a future deadline, and contact details.")
            return
        }
        runTask {
            val created = api.createRequest(RequestDraft(currentDraftId, hospitalId, facility, groupId, units,
                urgency, deadline.toString(), contact, notes))
            backStack.removeLastOrNull()
            backStack.add(Destination(Page.Requests, null, null))
            selectedTracker = created.id
            mutable.update { it.copy(page = Page.Tracker, workflows = it.workflows.copy(tracker = null,
                matches = emptyList(), triage = null, requiredBy = null)) }
            loadTracker(created.id)
        }
    }

    fun findMatches() = withTracker { id ->
        val result = api.matches(id)
        updateWorkflow { it.copy(matches = result) }
        if (result.isEmpty()) message("No eligible donors are available right now.")
    }

    fun inviteMatch(reference: String) = withTracker { id ->
        api.invite(id, InviteMatches(listOf(reference)))
        updateWorkflow { it.copy(matches = it.matches.filterNot { match -> match.donorReference == reference }) }
        loadTracker(id)
        message("Invitation sent.")
    }

    fun updateExternal(total: Int) = withTracker { id ->
        api.recordExternal(id, ExternalUnits(total))
        loadTracker(id)
        message("Externally arranged units updated.")
    }

    fun cancelTrackedRequest() = withTracker { id ->
        api.cancelRequest(id)
        loadTracker(id)
        message("Request cancelled.")
    }

    fun suggestPriority() = withTracker { id ->
        val result = api.triage(id)
        updateWorkflow { it.copy(triage = result) }
    }

    fun confirmDonation(id: Long, donorId: Long) = runTask {
        api.confirmDonation(id, donorId, DonationConfirmation())
        if (mutable.value.page == Page.Tracker) loadTracker(id) else readOperations(false)
        message("Donation confirmed.")
    }

    fun chooseOperations(tab: OperationsTab) {
        if (mutable.value.busy) return
        updateWorkflow { it.copy(tab = tab) }
        loadOperations(false)
    }

    fun decideReview(id: Long, approve: Boolean, reason: String?) = runTask {
        api.verify(id, VerificationDecision(approve, reason))
        readOperations(false)
        message(if (approve) "Verification approved." else "Verification rejected.")
    }

    fun getGuidance(topic: String) = runTask {
        val result = api.guidance(GuidanceTopic(topic))
        updateWorkflow { it.copy(guidance = result) }
    }

    private fun loadMyRequests(more: Boolean, clearMessage: Boolean = true) = runTask(clearMessage) { readRequests(more) }

    private suspend fun readRequests(more: Boolean) {
        val current = mutable.value.workflows.requests
        val rows = api.myRequests(if (more) current.lastOrNull()?.id else null)
        val bloodGroups = if (mutable.value.groups.isEmpty()) api.bloodGroups() else mutable.value.groups
        mutable.update { state -> state.copy(hasMore = rows.size == 25, groups = bloodGroups,
            workflows = state.workflows.copy(requests = ((if (more) current else emptyList()) + rows).distinctBy(RequestInfo::id))) }
    }

    private fun loadRequestOptions() = runTask {
        loadCities()
        val groups = if (mutable.value.groups.isEmpty()) api.bloodGroups() else mutable.value.groups
        val facilities = readHospitals()
        mutable.update { it.copy(groups = groups, workflows = it.workflows.copy(hospitals = facilities)) }
    }

    private suspend fun readHospitals(): List<Hospital> {
        val facilities = mutableListOf<Hospital>()
        var after = 0L
        do {
            val page = api.hospitals(after)
            facilities += page
            after = page.lastOrNull()?.id ?: after
        } while (page.size == 100)
        return facilities
    }

    private fun refreshTracker(clearMessage: Boolean = true) {
        val id = selectedTracker ?: return
        runTask(clearMessage) { loadTracker(id) }
    }

    private suspend fun loadTracker(id: Long) {
        val tracker = api.tracker(id)
        val groups = if (mutable.value.groups.isEmpty()) api.bloodGroups() else mutable.value.groups
        mutable.update { it.copy(groups = groups, workflows = it.workflows.copy(tracker = tracker,
            matches = if (tracker.canMatch) it.workflows.matches else emptyList())) }
    }

    private fun withTracker(action: suspend (Long) -> Unit) {
        val id = selectedTracker ?: return
        runTask { action(id) }
    }

    private fun loadOperations(more: Boolean) = runTask { readOperations(more) }

    private suspend fun readOperations(more: Boolean) {
        val current = mutable.value.workflows
        if (mutable.value.groups.isEmpty()) {
            val groups = api.bloodGroups()
            mutable.update { it.copy(groups = groups) }
        }
        when (current.tab) {
            OperationsTab.Reviews -> {
                val rows = api.verifications(if (more) current.reviews.lastOrNull()?.verificationId else null)
                mutable.update { it.copy(hasMore = rows.size == 25, workflows = it.workflows.copy(
                    reviews = (if (more) current.reviews else emptyList()) + rows)) }
            }
            OperationsTab.Pledges -> {
                val cursor = if (more) current.pledges.lastOrNull() else null
                val rows = api.pendingDonations(cursor?.requestId, cursor?.donorId)
                mutable.update { it.copy(hasMore = rows.size == 25, workflows = it.workflows.copy(
                    pledges = (if (more) current.pledges else emptyList()) + rows)) }
            }
            OperationsTab.Directory -> {
                loadCities()
                val hospitals = readHospitals()
                mutable.update { it.copy(hasMore = false, workflows = it.workflows.copy(hospitals = hospitals)) }
            }
            OperationsTab.Audit -> {
                val rows = api.audit(if (more) current.audit.lastOrNull()?.id else null)
                mutable.update { it.copy(hasMore = rows.size == 25, workflows = it.workflows.copy(
                    audit = (if (more) current.audit else emptyList()) + rows)) }
            }
        }
    }

    fun openFacility(facility: Hospital) {
        updateWorkflow { it.copy(facility = facility, staff = emptyList(), users = emptyList(), userQuery = null) }
        go(Page.AdminFacility)
    }

    private suspend fun loadStaff() {
        val id = mutable.value.workflows.facility?.id ?: return
        val staff = api.staff(id)
        updateWorkflow { it.copy(staff = staff) }
    }

    fun searchUsers(query: String) = runTask {
        val users = api.users(query)
        updateWorkflow { it.copy(users = users, userQuery = query) }
    }

    fun changeAssignment(userId: Long, assign: Boolean) = runTask {
        val hospital = mutable.value.workflows.facility ?: return@runTask
        if (assign) api.assign(hospital.id, userId) else api.unassign(hospital.id, userId)
        loadStaff()
        message(if (assign) "Verifier assigned." else "Verifier assignment removed.")
    }

    fun saveHospital(id: Long?, input: DirectoryHospital) = runTask {
        val hospital = if (id == null) api.addHospital(input) else api.updateHospital(id, input)
        val facilities = readHospitals()
        updateWorkflow { it.copy(hospitals = facilities, facility = if (id == null) it.facility else hospital) }
        message("Hospital saved.")
    }

    private fun updateWorkflow(transform: (WorkflowState) -> WorkflowState) {
        mutable.update { it.copy(workflows = transform(it.workflows)) }
    }

    private fun reconcileLive(notice: Notice? = null) {
        val snapshot = mutable.value
        viewModelScope.launch {
            try {
                loadUnreadCount()
            } catch (error: CancellationException) {
                throw error
            } catch (_: Exception) {
                // The next successful sync updates the badge.
            }
        }
        val trackedId = when (snapshot.page) {
            Page.Tracker -> selectedTracker
            Page.Detail -> selectedRequest
            Page.Requests, Page.Home -> null
            else -> {
                reloadList(false, announce = true)
                return
            }
        }
        if (trackedId != null && notice != null && notice.requestId != trackedId) return
        if (snapshot.busy) pendingRequestRefresh = snapshot.page else refreshVisibleRequest(snapshot.page)
    }

    private fun refreshVisibleRequest(page: Page) {
        when (page) {
            Page.Tracker -> refreshTracker(clearMessage = false)
            Page.Detail -> selectedRequest?.let { id -> runTask(clearMessage = false) { loadDetail(id) } }
            Page.Requests -> loadMyRequests(false, clearMessage = false)
            Page.Home -> runTask(clearMessage = false) { loadHome() }
            else -> Unit
        }
    }

    private fun runTask(clearMessage: Boolean = true, block: suspend () -> Unit) {
        if (mutable.value.busy) return
        mutable.update { it.copy(busy = true, message = if (clearMessage) null else it.message) }
        viewModelScope.launch {
            try {
                block()
            } catch (error: CancellationException) {
                throw error
            } catch (error: HttpException) {
                val detail = error.response()?.errorBody()?.use { body ->
                    runCatching { org.json.JSONObject(body.string()).optString("error").takeIf(String::isNotBlank) }.getOrNull()
                }
                message(detail ?: when (error.code()) {
                    400 -> "Check the information and try again."
                    401 -> "Sign-in could not be verified. Check your credentials or try again."
                    403 -> "Your role cannot perform this action."
                    404 -> "This information is no longer available."
                    409 -> "This change conflicts with existing data. Refresh and try again."
                    429 -> "Too many attempts. Wait a minute and try again."
                    503 -> "The server is temporarily unavailable."
                    else -> "The server could not complete your request."
                })
            } catch (error: Exception) {
                if (BuildConfig.DEBUG) android.util.Log.w("BloodLink", "Request failed: ${error.javaClass.simpleName}")
                message("Could not complete the request. Check your connection and try again.")
            } finally {
                mutable.update { it.copy(busy = false) }
                val refreshPage = pendingRequestRefresh
                pendingRequestRefresh = null
                if (refreshPage != null && mutable.value.page == refreshPage) refreshVisibleRequest(refreshPage)
                if (pendingInboxRefresh) {
                    pendingInboxRefresh = false
                    reloadList(false, announce = true)
                }
            }
        }
    }
}
