package com.bloodlink.app.data

import com.bloodlink.app.BuildConfig
import com.microsoft.signalr.HubConnection
import com.microsoft.signalr.HubConnectionBuilder
import io.reactivex.rxjava3.core.Completable
import io.reactivex.rxjava3.core.Single
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext
import java.util.concurrent.TimeUnit
import kotlin.coroutines.coroutineContext
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

internal class LiveAlerts(private val client: BloodLinkClient) {
    suspend fun listen(onConnected: () -> Unit, onNotice: (Notice) -> Unit) {
        var retry = 1_000L
        while (coroutineContext.isActive && client.sessionId.value != null) {
            var connection: HubConnection? = null
            try {
                client.api.account() // Refresh an expired access token before connecting.
                val closed = Channel<Unit>(Channel.CONFLATED)
                val hub = HubConnectionBuilder.create(BuildConfig.API_BASE_URL.trimEnd('/') + "/hubs/notifications")
                    .withAccessTokenProvider(Single.defer { Single.just(requireNotNull(client.accessToken())) })
                    .build()
                connection = hub
                hub.on("NotificationReceived", { notice: Notice -> onNotice(notice) }, Notice::class.java)
                hub.onClosed { closed.trySend(Unit) }
                hub.start().timeout(12, TimeUnit.SECONDS).awaitCompletion()
                retry = 1_000
                onConnected()
                closed.receive()
            } catch (error: CancellationException) {
                throw error
            } catch (_: Exception) {
                // Durable inbox remains available while the connection retries.
            } finally {
                withContext(NonCancellable + Dispatchers.IO) {
                    runCatching { connection?.stop()?.timeout(3, TimeUnit.SECONDS)?.blockingAwait() }
                }
            }
            delay(retry)
            retry = (retry * 2).coerceAtMost(30_000)
        }
    }

    private suspend fun Completable.awaitCompletion() = suspendCancellableCoroutine<Unit> { continuation ->
        val subscription = subscribe({ continuation.resume(Unit) }, { continuation.resumeWithException(it) })
        continuation.invokeOnCancellation { subscription.dispose() }
    }
}
