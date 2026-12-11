package com.bloodlink.app.data

import androidx.annotation.Keep
import retrofit2.Response
import retrofit2.Call
import retrofit2.http.*

interface BloodLinkApi : WorkflowApi {
    @POST("api/auth/login") suspend fun login(@Body input: LoginInput): Tokens
    @POST("api/auth/register") suspend fun register(@Body input: Registration): Account
    @POST("api/auth/refresh") fun refresh(@Body input: RefreshInput): Call<Tokens>
    @POST("api/auth/logout") fun logout(@Body input: RefreshInput): Call<Unit>
    @GET("api/auth/me") suspend fun account(): Account
    @GET("api/locations") suspend fun locations(): List<CityOption>
    @GET("api/blood-groups") suspend fun bloodGroups(): List<BloodGroup>
    @GET("api/donors/me") suspend fun profile(): Response<DonorProfile>
    @PUT("api/donors/me") suspend fun saveProfile(@Body profile: DonorProfile): DonorProfile
    @GET("api/donors/me/requests") suspend fun invitations(@Query("beforeId") beforeId: Long? = null): List<Invitation>
    @GET("api/donors/me/donations") suspend fun donations(@Query("beforeId") beforeId: Long? = null): List<Donation>
    @GET("api/requests/{id}") suspend fun request(@Path("id") id: Long): DonorRequest
    @POST("api/requests/{id}/response") suspend fun respond(@Path("id") id: Long, @Body input: DonorResponse)
    @GET("api/donors/me/active-pledge") suspend fun activePledge(): Response<DonorRequest>
    @POST("api/requests/{id}/withdraw") suspend fun withdraw(@Path("id") id: Long)
    @GET("api/hospitals") suspend fun hospitals(@Query("afterId") afterId: Long, @Query("limit") limit: Int = 100): List<Hospital>
    @GET("api/notifications") suspend fun notifications(@Query("beforeId") beforeId: Long? = null,
        @Query("unreadOnly") unreadOnly: Boolean? = null, @Query("priority") priority: String? = null): List<InboxEntry>
    @GET("api/notifications/unread-count") suspend fun unreadCount(): UnreadCount
    @PUT("api/notifications/read") suspend fun markAllRead()
    @PUT("api/notifications/{id}/read") suspend fun markRead(@Path("id") id: Long)
}

@Keep data class LoginInput(val email: String, val password: String)
@Keep data class Registration(val email: String, val displayName: String, val password: String, val role: String)
@Keep data class RefreshInput(val refreshToken: String)
@Keep data class Tokens(val accessToken: String, val refreshToken: String)
@Keep data class Account(val id: Long, val email: String, val displayName: String, val roles: List<String>)
@Keep data class BloodGroup(val id: Int, val abo: String, val rhPositive: Boolean) {
    val label get() = abo + if (rhPositive) "+" else "−"
}
@Keep data class DonorProfile(
    val bloodGroupId: Int,
    val birthDate: String,
    val city: String,
    val area: String,
    val preferredRadiusKm: Int,
    val isAvailable: Boolean,
    val wantsRequestAlerts: Boolean,
    val lastReportedDonationDate: String?,
    val latitude: Double?,
    val longitude: Double?,
    val locationConsent: Boolean = false,
    val locationConsentAtUtc: String? = null,
    val isEligibleToDonate: Boolean = false,
    val lastDonationDateUtc: String? = null,
    val nextEligibleDateUtc: String? = null,
    val daysRemaining: Int = 0,
    val hasSavedLocation: Boolean = false,
)
@Keep data class Invitation(
    val requestId: Long, val status: String, val invitedAtUtc: String, val reservationExpiresAtUtc: String?,
    val hospitalName: String?, val hospitalCity: String?, val hospitalArea: String?, val bloodGroupCode: String?,
    val urgency: String?, val unitsRequested: Int, val unitsFulfilled: Int, val verificationStatus: String?, val distanceBand: String?,
)
@Keep data class DonorRequest(
    val request: RequestInfo, val responseStatus: String?, val reservationExpiresAtUtc: String?,
    val hospital: HospitalSummary? = null, val distanceBand: String? = null, val directions: HospitalDirections? = null, val canRespond: Boolean = false,
)
@Keep data class RequestInfo(val id: Long, val hospitalId: Long, val bloodGroupId: Int, val status: String, val urgency: String,
    val unitsRequested: Int, val requiredByUtc: String, val externalUnitsConfirmed: Int = 0, val verificationStatus: String? = null,
    val hospitalName: String? = null, val hospitalCity: String? = null, val hospitalArea: String? = null,
    val bloodGroupCode: String? = null, val unitsFulfilled: Int = 0, val isHospitalVerified: Boolean = false)
@Keep data class DonorResponse(val accept: Boolean)
@Keep data class Hospital(val id: Long, val name: String, val city: String, val area: String,
    val latitude: Double = 0.0, val longitude: Double = 0.0)
@Keep data class Donation(val id: Long, val requestId: Long, val hospitalId: Long, val units: Int, val donatedAtUtc: String,
    val hospitalName: String?, val hospitalCity: String?, val hospitalArea: String?, val bloodGroupCode: String?,
    val urgency: String?, val unitsRequested: Int, val unitsFulfilled: Int, val verificationStatus: String?,
    val confirmedBy: String?, val distanceBand: String?)
@Keep data class Notice(val notificationId: Long, val type: String, val requestId: Long, val requestStatus: String?,
    val priority: String, val occurredAtUtc: String,
    val hospitalName: String? = null, val hospitalCity: String? = null, val hospitalArea: String? = null,
    val bloodGroupCode: String? = null, val urgency: String? = null, val unitsRequested: Int = 0,
    val unitsFulfilled: Int = 0, val verificationStatus: String? = null, val destination: String? = null)
@Keep data class CityOption(val name: String, val areas: List<String>)
@Keep data class UnreadCount(val count: Int)
@Keep data class InboxEntry(val notification: Notice, val readAtUtc: String?)
