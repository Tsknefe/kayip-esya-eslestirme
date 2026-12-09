package com.tsknefe.kayip_esya_mobile

import io.flutter.embedding.android.FlutterActivity
import io.flutter.embedding.engine.FlutterEngine
import io.flutter.plugin.common.MethodChannel

class MainActivity : FlutterActivity() {
    override fun configureFlutterEngine(flutterEngine: FlutterEngine) {
        super.configureFlutterEngine(flutterEngine)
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
