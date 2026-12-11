package com.bloodlink.app.data

import android.content.Context
import com.bloodlink.app.BuildConfig
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.withContext
import okhttp3.OkHttpClient
import retrofit2.Retrofit
import retrofit2.converter.gson.GsonConverterFactory
import java.io.IOException
import java.util.UUID

internal class BloodLinkClient(context: Context) {
    private val store = SessionStore(context)
    private val refreshLock = Any()
    @Volatile private var session = store.read()
    private val sessionState = MutableStateFlow(session?.id)
    val sessionId = sessionState.asStateFlow()

    private val publicHttp = OkHttpClient.Builder()
        .followRedirects(false).followSslRedirects(false)
        .callTimeout(20, java.util.concurrent.TimeUnit.SECONDS)
        .build()
    private val publicApi = createApi(publicHttp)
    val api = createApi(publicHttp.newBuilder()
        .addInterceptor { chain ->
            val current = session
            val request = if (current == null) chain.request() else chain.request().newBuilder()
                .header("Authorization", "Bearer ${current.tokens.accessToken}")
                .tag(Session::class.java, current).build()
            chain.proceed(request)
        }
        .authenticator { _, response ->
            val sent = response.request.tag(Session::class.java) ?: return@authenticator null
            if (response.priorResponse != null) return@authenticator null
            val refreshed = try { refresh(sent) } catch (_: IOException) { null }
                ?: return@authenticator null
            response.request.newBuilder().header("Authorization", "Bearer ${refreshed.tokens.accessToken}").build()
        }.build())

    suspend fun login(input: LoginInput): Account {
        val tokens = publicApi.login(input)
        val signedIn = Session(UUID.randomUUID().toString(), tokens)
        withContext(Dispatchers.IO) { synchronized(refreshLock) { replace(signedIn) } }
        return api.account()
    }

    suspend fun register(input: Registration) = publicApi.register(input)

    suspend fun logout(): Boolean = withContext(Dispatchers.IO) {
        synchronized(refreshLock) {
            val current = session
            replace(null)
            if (current == null) return@synchronized true
            try {
                val response = publicApi.logout(RefreshInput(current.tokens.refreshToken)).execute()
                response.errorBody()?.close()
                response.isSuccessful
            } catch (_: IOException) {
                false
            }
        }
    }

    fun accessToken(): String? = session?.tokens?.accessToken

    private fun refresh(sent: Session): Session? = synchronized(refreshLock) {
        val current = session ?: return@synchronized null
        if (current.id != sent.id) return@synchronized null
        if (current.tokens.accessToken != sent.tokens.accessToken) return@synchronized current

        val response = publicApi.refresh(RefreshInput(current.tokens.refreshToken)).execute()
        if (response.code() == 401) {
            response.errorBody()?.close()
            replace(null)
            return@synchronized null
        }
        if (!response.isSuccessful) {
            response.errorBody()?.close()
            return@synchronized null
        }
        val tokens = response.body() ?: return@synchronized null
        val rotated = current.copy(tokens = tokens)
        replace(rotated)
        rotated
    }

    private fun replace(value: Session?) {
        if (value == null) {
            session = null
            sessionState.value = null
            store.clear()
        } else {
            store.write(value)
            session = value
            sessionState.value = value.id
        }
    }

    private fun createApi(client: OkHttpClient): BloodLinkApi = Retrofit.Builder()
        .baseUrl(BuildConfig.API_BASE_URL)
        .client(client)
        .addConverterFactory(GsonConverterFactory.create())
        .build().create(BloodLinkApi::class.java)
}
