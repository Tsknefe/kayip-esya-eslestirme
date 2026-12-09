package com.tsknefe.kayip_esya_mobile

import java.net.URI
import java.net.URISyntaxException

internal object PhotoReleasePolicy {
    const val trustedOrigin = "http://127.0.0.1:5173"

    private val token =
        Regex("ke-[0-9a-f]{32}\\.(jpg|jpeg|png|webp)")

    private fun parse(value: String?): URI? {
        if (value.isNullOrEmpty()) return null

        return try {
            URI(value)
        } catch (_: URISyntaxException) {
            null
        }
    }

    private fun trustedAuthority(uri: URI): Boolean =
        !uri.isOpaque &&
            uri.scheme == "http" &&
            uri.host == "127.0.0.1" &&
            uri.port == 5173 &&
            uri.rawUserInfo == null &&
            uri.rawAuthority == "127.0.0.1:5173"

    private fun allowedOrigin(value: String?): Boolean {
        val uri = parse(value) ?: return false

        return trustedAuthority(uri) &&
            (uri.rawPath.isNullOrEmpty() || uri.rawPath == "/") &&
            uri.rawQuery == null &&
            uri.rawFragment == null
    }

    private fun allowedPage(value: String?): Boolean {
        val uri = parse(value) ?: return false

        return trustedAuthority(uri) &&
            uri.rawPath in setOf(
                "/user-portal/",
                "/user-portal/index.html"
            ) &&
            uri.rawQuery in setOf(
                null,
                "mode=student",
                "mode=staff"
            ) &&
            uri.rawFragment in setOf(
                null,
                "main-content"
            )
    }

    fun accepts(
        installedView: Boolean,
        isMainFrame: Boolean,
        sourceOrigin: String?,
        currentPage: String?,
        isStringMessage: Boolean,
        name: String?
    ): Boolean {
        return installedView &&
            isMainFrame &&
            allowedOrigin(sourceOrigin) &&
            allowedPage(currentPage) &&
            isStringMessage &&
            name != null &&
            name.length <= 40 &&
            token.matches(name)
    }
}
