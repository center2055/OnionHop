package io.github.center2055.onionhop.net

import java.io.IOException
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException
import kotlinx.coroutines.suspendCancellableCoroutine
import okhttp3.Call
import okhttp3.Callback
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response

/** A way to a website that does not show the user's address to it. */
fun interface WebRoute {
    /**
     * Returns the answer if it is a success and not longer than [maxBytes], and fails with [IOException] otherwise.
     * There is no limit for the whole time: the caller sets one.
     */
    suspend fun fetch(request: Request, maxBytes: Long): WebText
}

/** [date] and [age] are the HTTP headers of those names. */
data class WebText(val text: String, val date: String? = null, val age: String? = null)

internal suspend fun OkHttpClient.fetchText(request: Request, maxBytes: Long): WebText = send(request) { response ->
    if (!response.isSuccessful) throw IOException("HTTP status ${response.code}")
    val body = response.body.source()
    if (body.request(maxBytes + 1)) throw IOException("The answer is too long")
    WebText(body.readUtf8(), response.header("Date"), response.header("Age"))
}

/** [read] runs on a background thread, and the response is closed after it. */
internal suspend fun <T> OkHttpClient.send(request: Request, read: (Response) -> T): T =
    suspendCancellableCoroutine { waiting ->
        val call = newCall(request)
        waiting.invokeOnCancellation { call.cancel() }
        call.enqueue(
            object : Callback {
                override fun onFailure(call: Call, e: IOException) = waiting.resumeWithException(e)

                override fun onResponse(call: Call, response: Response) {
                    runCatching { response.use(read) }
                        .onSuccess { waiting.resume(it) }
                        .onFailure { waiting.resumeWithException(it) }
                }
            },
        )
    }
