package com.tsknefe.kayip_esya_mobile

import android.content.pm.ApplicationInfo
import android.webkit.WebView
import androidx.webkit.WebMessageCompat
import androidx.webkit.WebViewCompat
import androidx.webkit.WebViewFeature
import io.flutter.embedding.android.FlutterActivity
import io.flutter.embedding.engine.FlutterEngine
import io.flutter.plugin.common.MethodChannel
import io.flutter.embedding.engine.plugins.FlutterPlugin
import io.flutter.plugins.webviewflutter.WebViewFlutterAndroidExternalApi

class MainActivity : FlutterActivity() {
    override fun configureFlutterEngine(flutterEngine: FlutterEngine) {
        super.configureFlutterEngine(flutterEngine)

        // Development-only photo channels must not exist in release.
        val debuggable = (
            applicationInfo.flags and ApplicationInfo.FLAG_DEBUGGABLE
        ) != 0

        if (!debuggable) return

        flutterEngine.plugins.add(PhotoReleaseBridge())
        MethodChannel(flutterEngine.dartExecutor.binaryMessenger, "kayip_esya/photo_cache")
            .setMethodCallHandler { call, result ->
                if (call.method == "getCacheDirectory") {
                    try {
                        result.success(cacheDir.canonicalPath)
                    } catch (_: java.io.IOException) {
                        result.error("CACHE_UNAVAILABLE", "Cache unavailable", null)
                    }
                } else {
                    result.notImplemented()
                }
            }
    }
}

/** Debug-only bridge. Do not fall back to addJavascriptInterface. */
private class PhotoReleaseBridge : FlutterPlugin {
    private var channel: MethodChannel? = null
    private var installedView: WebView? = null
    private val origin = PhotoReleasePolicy.trustedOrigin
    private val objectName = "KayipMobilePhotoRelease"

    override fun onAttachedToEngine(binding: FlutterPlugin.FlutterPluginBinding) {
        val messenger = MethodChannel(binding.binaryMessenger, "kayip_esya/photo_release")
        channel = messenger
        messenger.setMethodCallHandler { call, result ->
            if (call.method != "install") {
                result.notImplemented()
            } else {
                val debug = (binding.applicationContext.applicationInfo.flags and
                    ApplicationInfo.FLAG_DEBUGGABLE) != 0
                val id = call.arguments as? Number
                if (!debug || id == null ||
                    !WebViewFeature.isFeatureSupported(WebViewFeature.WEB_MESSAGE_LISTENER)) {
                    result.success(false)
                } else {
                    try {
                        val web = WebViewFlutterAndroidExternalApi.getWebView(binding, id.toLong())
                        if (web == null) {
                            result.success(false)
                        } else {
                            removeListener()
                            WebViewCompat.addWebMessageListener(web, objectName, setOf(origin)) {
                                    view, message, sourceOrigin, isMainFrame, _ ->
                                val isString =
                                    message.type == WebMessageCompat.TYPE_STRING
                                val name = if (isString) message.data else null

                                if (PhotoReleasePolicy.accepts(
                                        installedView = view === installedView,
                                        isMainFrame = isMainFrame,
                                        sourceOrigin = sourceOrigin.toString(),
                                        currentPage = view.url,
                                        isStringMessage = isString,
                                        name = name
                                    )) {
                                    channel?.invokeMethod("releasePhoto", name)
                                }
                            }
                            installedView = web
                            result.success(true)
                        }
                    } catch (_: RuntimeException) {
                        result.error("BRIDGE_UNAVAILABLE", "Secure bridge unavailable", null)
                    }
                }
            }
        }
    }

    private fun removeListener() {
        val web = installedView ?: return
        installedView = null
        WebViewCompat.removeWebMessageListener(web, objectName)
    }

    override fun onDetachedFromEngine(binding: FlutterPlugin.FlutterPluginBinding) {
        channel?.setMethodCallHandler(null)
        channel = null
        try {
            removeListener()
        } catch (_: RuntimeException) {
            // The engine may already have destroyed this WebView.
        }
    }
}
