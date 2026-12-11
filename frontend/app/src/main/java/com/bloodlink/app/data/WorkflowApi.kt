package com.bloodlink.app.data

import androidx.annotation.Keep
import retrofit2.http.Body
import retrofit2.http.GET
import retrofit2.http.PUT
import retrofit2.http.DELETE
import retrofit2.http.POST
import retrofit2.http.Path
import retrofit2.http.Query

interface WorkflowApi {
    @GET("api/requests/mine") suspend fun myRequests(@Query("beforeId") beforeId: Long? = null): List<RequestInfo>
    @POST("api/requests") suspend fun createRequest(@Body input: RequestDraft): RequestInfo
    @GET("api/requests/{id}/tracking") suspend fun tracker(@Path("id") id: Long): RequestTracker
    @GET("api/requests/{id}/matches") suspend fun matches(@Path("id") id: Long): List<DonorMatch>
    @POST("api/requests/{id}/invitations") suspend fun invite(@Path("id") id: Long, @Body input: InviteMatches): InvitationResult
    @POST("api/requests/{id}/cancel") suspend fun cancelRequest(@Path("id") id: Long)
    @POST("api/requests/{id}/external-fulfillment") suspend fun recordExternal(@Path("id") id: Long, @Body input: ExternalUnits): RequestInfo
    @POST("api/requests/{id}/donations/{donorId}/confirm") suspend fun confirmDonation(
        @Path("id") id: Long, @Path("donorId") donorId: Long, @Body input: DonationConfirmation,
    ): ConfirmedId
    @GET("api/operations/me") suspend fun operationsAccess(): OperationsAccess
    @GET("api/operations/verifications") suspend fun verifications(@Query("afterId") afterId: Long? = null): List<VerificationItem>
    @POST("api/operations/verifications/{id}/decision") suspend fun verify(@Path("id") id: Long, @Body input: VerificationDecision)
    @GET("api/operations/donations/pending") suspend fun pendingDonations(
        @Query("beforeRequestId") beforeRequestId: Long? = null, @Query("beforeDonorId") beforeDonorId: Long? = null,
    ): List<PendingDonation>
    @GET("api/operations/audit") suspend fun audit(@Query("beforeId") beforeId: Long? = null): List<AuditEntry>
    @GET("api/admin/users") suspend fun users(@Query("q") query: String): List<DirectoryUser>
    @GET("api/admin/hospitals/{id}/verifiers") suspend fun staff(@Path("id") id: Long): List<DirectoryUser>
    @PUT("api/admin/hospitals/{id}/verifiers/{userId}") suspend fun assign(@Path("id") id: Long, @Path("userId") userId: Long)
    @DELETE("api/admin/hospitals/{id}/verifiers/{userId}") suspend fun unassign(@Path("id") id: Long, @Path("userId") userId: Long)
    @POST("api/admin/hospitals") suspend fun addHospital(@Body input: DirectoryHospital): Hospital
    @PUT("api/admin/hospitals/{id}") suspend fun updateHospital(@Path("id") id: Long, @Body input: DirectoryHospital): Hospital
    @POST("api/ai/guidance") suspend fun guidance(@Body input: GuidanceTopic): GuidanceReply
    @POST("api/requests/{id}/triage") suspend fun triage(@Path("id") id: Long): TriageReply
}

@Keep data class NewHospital(val name: String, val city: String, val area: String?, val latitude: Double? = null, val longitude: Double? = null)
@Keep data class RequestDraft(
    val clientRequestId: String, val hospitalId: Long?, val hospital: NewHospital?, val bloodGroupId: Int, val units: Int,
    val urgency: String, val requiredByUtc: String, val contact: String, val notes: String?,
)
@Keep data class HospitalSummary(val id: Long, val name: String, val city: String, val area: String, val isVerified: Boolean = false)
@Keep data class HospitalDirections(val latitude: Double, val longitude: Double)
@Keep data class RequestTracker(
    val request: RequestInfo, val hospital: HospitalSummary, val verificationStatus: String, val verificationReason: String?,
    val eligibleMatches: Int?, val invited: Int, val activePledges: Int, val confirmedUnits: Int, val canMatch: Boolean,
    val canCancel: Boolean, val canRecordExternal: Boolean, val responses: List<TrackedResponse>,
)
@Keep data class TrackedResponse(val donorId: Long, val status: String, val reservationExpiresAtUtc: String?, val canConfirm: Boolean, val confirmedBy: String? = null)
@Keep data class DonorMatch(val donorReference: String, val distanceBand: String)
@Keep data class InviteMatches(val donorReferences: List<String>)
@Keep data class InvitationResult(val invited: Int, val alreadyInvited: Int)
@Keep data class ExternalUnits(val totalExternalUnits: Int)
@Keep data class DonationConfirmation(val donatedAtUtc: String? = null)
@Keep data class ConfirmedId(val id: Long)
@Keep data class OperationsAccess(val isAdmin: Boolean, val hospitalIds: List<Long>) {
    val available get() = isAdmin || hospitalIds.isNotEmpty()
}
@Keep data class VerificationItem(val verificationId: Long, val requestId: Long?, val hospitalId: Long,
    val hospitalName: String, val city: String, val area: String, val isVerified: Boolean,
    val createdAtUtc: String, val urgency: String?, val units: Int?, val requiredByUtc: String?,
    val bloodGroupId: Int?, val latitude: Double, val longitude: Double,
    val bloodGroupCode: String?, val contact: String?, val notes: String?)
@Keep data class VerificationDecision(val approve: Boolean, val reason: String?)
@Keep data class PendingDonation(val requestId: Long, val donorId: Long, val hospitalName: String,
    val respondedAtUtc: String?, val reservationExpiresAtUtc: String?)
@Keep data class AuditEntry(val id: Long, val requestId: Long?, val actorUserId: Long?, val action: String,
    val entityType: String, val entityKey: String, val occurredAtUtc: String, val detailsJson: String?)
@Keep data class DirectoryHospital(val name: String, val city: String, val area: String, val isVerified: Boolean = true)
@Keep data class DirectoryUser(val id: Long, val displayName: String, val email: String)
@Keep data class GuidanceTopic(val topic: String)
@Keep data class GuidanceReply(val guidance: String, val source: String)
@Keep data class TriageReply(val suggestedPriority: String, val source: String)
