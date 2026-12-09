package com.tsknefe.kayip_esya_mobile

import android.content.pm.ApplicationInfo
import android.os.Process
import android.security.NetworkSecurityPolicy
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import java.io.IOException
import java.net.HttpURLConnection
import java.net.Proxy
import java.net.URL
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith

@RunWith(AndroidJUnit4::class)
class NetworkSecurityInstrumentedTest {

    private val policy: NetworkSecurityPolicy
        get() = NetworkSecurityPolicy.getInstance()

    @Before
    fun verifyTargetProcess() {
        val context =
            InstrumentationRegistry.getInstrumentation().targetContext

        assertEquals(
            "com.tsknefe.kayip_esya_mobile",
            context.packageName
        )

        assertEquals(
            context.applicationInfo.uid,
            Process.myUid()
        )
    }

    @Test
    fun targetApplicationDisablesBackup() {
        val context =
            InstrumentationRegistry.getInstrumentation().targetContext

        val flags = context.applicationInfo.flags

        assertTrue(
            flags and ApplicationInfo.FLAG_DEBUGGABLE != 0
        )

        assertFalse(
            flags and ApplicationInfo.FLAG_ALLOW_BACKUP != 0
        )
    }

    @Test
    fun exactIpv4LoopbackAllowsCleartext() {
        assertTrue(
            policy.isCleartextTrafficPermitted("127.0.0.1")
        )
    }

    @Test
    fun otherHostsDenyCleartextByPolicy() {
        assertFalse(policy.isCleartextTrafficPermitted)

        for (host in listOf(
            "localhost",
            "127.0.0.2",
            "10.0.2.2",
            "192.168.1.1",
            "example.invalid"
        )) {
            assertFalse(
                host,
                policy.isCleartextTrafficPermitted(host)
            )
        }
    }

    @Test
    fun loopbackApiHealthRequestSucceeds() {
        val connection = URL(
            "http://127.0.0.1:5087/health"
        ).openConnection(Proxy.NO_PROXY) as HttpURLConnection

        try {
            connection.requestMethod = "GET"
            connection.connectTimeout = 5000
            connection.readTimeout = 5000
            connection.instanceFollowRedirects = false

            assertEquals(200, connection.responseCode)

            val response = connection.inputStream
                .bufferedReader()
                .use { it.readText() }

            assertEquals(
                "ok",
                JSONObject(response).getString("status")
            )
        } finally {
            connection.disconnect()
        }
    }

    @Test
    fun nonLoopbackHttpRequestIsRejectedBySecurityPolicy() {
        val connection = URL(
            "http://10.0.2.2:5087/health"
        ).openConnection(Proxy.NO_PROXY) as HttpURLConnection

        try {
            connection.requestMethod = "GET"
            connection.connectTimeout = 3000
            connection.readTimeout = 3000
            connection.instanceFollowRedirects = false

            val code = connection.responseCode

            fail("Unexpected cleartext HTTP response: $code")
        } catch (error: IOException) {
            val message = error.message.orEmpty()

            assertTrue(
                "Expected explicit cleartext rejection; got: $message",
                message.contains("cleartext", ignoreCase = true) &&
                    message.contains("not permitted", ignoreCase = true)
            )
        } finally {
            connection.disconnect()
        }
    }
}
