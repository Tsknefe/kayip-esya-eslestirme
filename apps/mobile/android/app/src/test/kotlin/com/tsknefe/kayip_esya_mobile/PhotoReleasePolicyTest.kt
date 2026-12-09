package com.tsknefe.kayip_esya_mobile

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class PhotoReleasePolicyTest {

    private val origin = "http://127.0.0.1:5173"
    private val page = "$origin/user-portal/?mode=student"
    private val valid = "ke-0123456789abcdef0123456789abcdef.jpg"

    private fun accepts(
        installed: Boolean = true,
        main: Boolean = true,
        source: String? = origin,
        current: String? = page,
        stringMessage: Boolean = true,
        name: String? = valid
    ): Boolean = PhotoReleasePolicy.accepts(
        installedView = installed,
        isMainFrame = main,
        sourceOrigin = source,
        currentPage = current,
        isStringMessage = stringMessage,
        name = name
    )

    @Test
    fun trustedMainFrameAcceptsValidTokens() {
        assertTrue(accepts())
        assertTrue(accepts(source = "$origin/"))

        for (ext in listOf("jpg", "jpeg", "png", "webp")) {
            assertTrue(accepts(name = valid.substringBeforeLast('.') + ".$ext"))
        }
    }

    @Test
    fun childFrameIsRejected() {
        assertFalse(accepts(main = false))
    }

    @Test
    fun differentWebViewIsRejected() {
        assertFalse(accepts(installed = false))
    }

    @Test
    fun foreignOriginIsRejected() {
        assertFalse(accepts(source = "http://127.0.0.1:5087"))
        assertFalse(accepts(source = "http://localhost:5173"))
        assertFalse(accepts(source = "$origin/other"))
        assertFalse(accepts(source = "$origin?query=1"))
    }

    @Test
    fun wrongProtocolHostOrPortIsRejected() {
        for (bad in listOf(
            "https://127.0.0.1:5173",
            "http://127.0.0.1:5174",
            "http://127.0.0.1",
            "http://127.0.0.2:5173",
            "http://127.0.0.1.example.invalid:5173"
        )) {
            assertFalse(accepts(source = bad))
            assertFalse(accepts(current = "$bad/user-portal/"))
        }
    }

    @Test
    fun userInfoIsRejected() {
        val bad = "http://user@127.0.0.1:5173"

        assertFalse(accepts(source = bad))
        assertFalse(accepts(current = "$bad/user-portal/"))
    }

    @Test
    fun nonPortalPagesAreRejected() {
        for (path in listOf(
            "/",
            "/admin-panel/",
            "/user-portal-other/",
            "/user-portal/../admin/"
        )) {
            assertFalse(accepts(current = origin + path))
        }
    }

    @Test
    fun nonStringMessagesAreRejected() {
        assertFalse(accepts(stringMessage = false))
    }

    @Test
    fun invalidTokensAreRejected() {
        for (bad in listOf(
            "",
            "../$valid",
            "/cache/$valid",
            valid.replace(".jpg", ".exe"),
            valid.replace("abcdef", "ABCDEF"),
            "$valid\n",
            "x".repeat(4096)
        )) {
            assertFalse(accepts(name = bad))
        }

        assertFalse(accepts(name = null))
    }

    @Test
    fun onlyReviewedPortalDocumentsMayReleasePhotos() {
        for (path in listOf(
            "/user-portal/",
            "/user-portal/index.html",
            "/user-portal/?mode=student",
            "/user-portal/?mode=staff",
            "/user-portal/?mode=student#main-content"
        )) {
            assertTrue(path, accepts(current = origin + path))
        }
    }

    @Test
    fun unreviewedPortalDocumentsAndParametersAreRejected() {
        for (path in listOf(
            "/user-portal/gizlilik-taslagi.html",
            "/user-portal/unknown.html",
            "/user-portal/app.js",
            "/user-portal/%2e%2e/",
            "/user-portal/%2findex.html",
            "/user-portal/?mode=admin",
            "/user-portal/?mode=student&mode=staff",
            "/user-portal/?other=1",
            "/user-portal/#unexpected"
        )) {
            assertFalse(path, accepts(current = origin + path))
        }
    }

    @Test
    fun missingAndMalformedUrlsAreRejected() {
        for (bad in listOf(
            null,
            "",
            "about:blank",
            "file:///data/test.html",
            "http://[invalid",
            "not a URL"
        )) {
            assertFalse(accepts(source = bad))
            assertFalse(accepts(current = bad))
        }
    }
}
