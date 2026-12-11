import 'package:image_picker/image_picker.dart';
import 'package:webview_flutter_android/webview_flutter_android.dart';

import 'dart:io';

import 'package:flutter/foundation.dart';
import 'package:flutter/services.dart';

import 'photo_transfer_cache.dart';
import 'portal_navigation_policy.dart';
import 'portal_document_epoch.dart';

import 'package:material_ui/material_ui.dart';
import 'package:webview_flutter/webview_flutter.dart';

void main() {
  WidgetsFlutterBinding.ensureInitialized();

  runApp(
    const MaterialApp(
      debugShowCheckedModeBanner: false,
      home: kDebugMode
          ? PortalWebView()
          : Scaffold(body: Center(child: Text('Development preview only.'))),
    ),
  );
}

class PortalWebView extends StatefulWidget {
  const PortalWebView({super.key});

  @override
  State<PortalWebView> createState() => _PortalWebViewState();
}

class _PortalWebViewState extends State<PortalWebView> {
  WebViewController? controller;
  bool failed = false;
  bool selectingPhoto = false;
  final _documentEpoch = PortalDocumentEpoch();
  String? _lastPortalUrl;
  bool _returningToPortal = false;
  static const _releaseBridge = MethodChannel('kayip_esya/photo_release');

  bool _canUsePhotoBridge(WebViewController web) =>
      mounted && !failed && identical(controller, web);

  @override
  void dispose() {
    _documentEpoch.invalidate();
    _releaseBridge.setMethodCallHandler(null);
    super.dispose();
  }

  static final portal = Uri.parse('http://127.0.0.1:5173/user-portal/');

  @override
  void initState() {
    super.initState();
    initialize();
  }

  Future<void> initialize() async {
    if (!kDebugMode || !Platform.isAndroid) {
      if (mounted) setState(() => failed = true);
      return;
    }

    try {
      final cachePath = await const MethodChannel('kayip_esya/photo_cache')
          .invokeMethod<String>('getCacheDirectory');
      if (cachePath == null) throw StateError('Cache unavailable.');
      final photoCache = await PhotoTransferCache.open(Directory(cachePath));
      final picker = ImagePicker();
      // A lost result cannot be associated safely with the old WebView report.
      // Discard only validated picker copies; never silently upload a lost result.
      try {
        final lost = await picker.retrieveLostData();
        for (final file in lost.files ?? <XFile>[]) {
          await photoCache.discardPickerResult(file.path);
        }
      } catch (_) {
        debugPrint('Lost photo recovery could not be completed.');
      }
      if (!mounted) return;
      final web = WebViewController();
      // Complete native WebView initialization before resolving its identifier.
      await web.setJavaScriptMode(JavaScriptMode.unrestricted);
      if (!mounted) return;
      final platform = web.platform;
      if (platform is AndroidWebViewController) {
        _releaseBridge.setMethodCallHandler((call) async {
          if (!_canUsePhotoBridge(web) ||
              call.method != 'releasePhoto' ||
              call.arguments is! String) {
            return;
          }
          try {
            final epoch = _documentEpoch.capture();
            final url = await web.currentUrl();
            if (!_canUsePhotoBridge(web) ||
                !_documentEpoch.isCurrent(epoch) ||
                !PortalNavigationPolicy.allowsPhotoAccess(url)) {
              return;
            }
            await photoCache.release(call.arguments as String);
          } catch (_) {
            debugPrint('Photo release deferred until restart.');
          }
        });
        final installed = await _releaseBridge.invokeMethod<bool>(
          'install',
          platform.webViewIdentifier,
        );
        if (installed != true) {
          throw StateError('Secure photo release bridge unavailable.');
        }
        debugPrint('Secure photo release bridge installed.');
        if (!mounted) return;
        await platform.setOnShowFileSelector((params) async {
          if (selectingPhoto || !_canUsePhotoBridge(web)) return <String>[];
          selectingPhoto = true;
          final selectedEpoch = _documentEpoch.capture();
          XFile? selected;
          File? staged;
          bool handedOver = false;
          try {
            final currentUrl = await web.currentUrl();

            if (!_canUsePhotoBridge(web) ||
                !_documentEpoch.allowsSelection(
                  selectedEpoch,
                  originalUrl: currentUrl,
                  currentUrl: currentUrl,
                )) {
              return <String>[];
            }

            const supported = {
              'image/*',
              'image/jpeg',
              'image/png',
              'image/webp',
            };

            final types = params.acceptTypes
                .expand((value) => value.split(','))
                .map((value) => value.trim().toLowerCase())
                .where((value) => value.isNotEmpty)
                .toList();

            if (types.isEmpty ||
                types.any((value) => !supported.contains(value))) {
              return <String>[];
            }

            if (params.mode != FileSelectorMode.open ||
                params.isCaptureEnabled) {
              return <String>[];
            }

            if (!_canUsePhotoBridge(web) ||
                !_documentEpoch.isCurrent(selectedEpoch)) {
              return <String>[];
            }

            if (!mounted) return <String>[];

            final source = await showDialog<ImageSource>(
              context: context,
              builder: (dialogContext) => SimpleDialog(
                title: const Text("Foto\u011fraf ekle"),
                children: [
                  SimpleDialogOption(
                    onPressed: () =>
                        Navigator.of(dialogContext).pop(ImageSource.camera),
                    child: const ListTile(
                      leading: Icon(Icons.camera_alt_outlined),
                      title: Text("Foto\u011fraf \u00e7ek"),
                      subtitle: Text(
                        "Cihaz\u0131n kameras\u0131n\u0131 kullan",
                      ),
                    ),
                  ),
                  SimpleDialogOption(
                    onPressed: () =>
                        Navigator.of(dialogContext).pop(ImageSource.gallery),
                    child: const ListTile(
                      leading: Icon(Icons.photo_library_outlined),
                      title: Text("Galeriden se\u00e7"),
                      subtitle: Text("Mevcut bir foto\u011fraf\u0131 kullan"),
                    ),
                  ),
                  SimpleDialogOption(
                    onPressed: () => Navigator.of(dialogContext).pop(),
                    child: const Text("Vazge\u00e7"),
                  ),
                ],
              ),
            );

            if (source == null || !_canUsePhotoBridge(web)) return <String>[];

            final beforePickerUrl = await web.currentUrl();

            if (!_canUsePhotoBridge(web) ||
                !_documentEpoch.allowsSelection(
                  selectedEpoch,
                  originalUrl: currentUrl,
                  currentUrl: beforePickerUrl,
                )) {
              return <String>[];
            }

            final file = await picker.pickImage(source: source);
            selected = file;

            final latestUrl = await web.currentUrl();

            if (!_canUsePhotoBridge(web) ||
                !_documentEpoch.allowsSelection(
                  selectedEpoch,
                  originalUrl: currentUrl,
                  currentUrl: latestUrl,
                )) {
              return <String>[];
            }

            if (file == null || !_canUsePhotoBridge(web)) {
              return <String>[];
            }

            final path = file.path.toLowerCase();

            if (!path.endsWith('.jpg') &&
                !path.endsWith('.jpeg') &&
                !path.endsWith('.png') &&
                !path.endsWith('.webp')) {
              return <String>[];
            }

            staged = await photoCache.stage(file.path);
            if (staged == null || !_canUsePhotoBridge(web)) return <String>[];

            final handoverUrl = await web.currentUrl();

            if (!_canUsePhotoBridge(web) ||
                !_documentEpoch.allowsSelection(
                  selectedEpoch,
                  originalUrl: currentUrl,
                  currentUrl: handoverUrl,
                )) {
              return <String>[];
            }
            handedOver = true;
            return <String>[staged.uri.toString()];
          } catch (_) {
            debugPrint('Photo selection failed.');
            return <String>[];
          } finally {
            try {
              if (!handedOver && staged != null) {
                await photoCache.release(staged.uri.pathSegments.last);
              }
              if (selected != null) {
                await photoCache.discardPickerResult(selected.path);
              }
            } catch (_) {
              debugPrint('Photo cleanup could not be completed.');
            } finally {
              selectingPhoto = false;
            }
          }
        });
      } else {
        throw StateError('Android WebView required.');
      }

      await web.setBackgroundColor(const Color(0xFFF7F5ED));

      await web.setNavigationDelegate(
        NavigationDelegate(
          onPageStarted: _onPortalDocumentChanged,
          onUrlChange: (change) => _onPortalDocumentChanged(change.url),
          onNavigationRequest: (request) {
            final allowed = PortalNavigationPolicy.allowsNavigation(
              request.url,
              isMainFrame: request.isMainFrame,
            );

            if (allowed) {
              _documentEpoch.invalidate();
            }

            return allowed
                ? NavigationDecision.navigate
                : NavigationDecision.prevent;
          },
          onWebResourceError: (error) {
            if (mounted && error.isForMainFrame == true) {
              _documentEpoch.invalidate();
              setState(() => failed = true);
            }
          },
        ),
      );

      if (!mounted) return;

      setState(() => controller = web);

      await web.loadRequest(portal);
    } catch (_) {
      _documentEpoch.invalidate();
      if (mounted) setState(() => failed = true);
    }
  }

  void _onPortalDocumentChanged(String? url) {
    _documentEpoch.invalidate();

    if (PortalNavigationPolicy.allowsPhotoAccess(url)) {
      _lastPortalUrl = url;
    }
  }

  Future<void> _returnFromPrivacy() async {
    if (!mounted || selectingPhoto || _returningToPortal) {
      return;
    }

    final web = controller;

    if (web == null) {
      return;
    }

    _returningToPortal = true;

    try {
      final currentUrl = await web.currentUrl();

      if (!mounted || !identical(controller, web)) {
        return;
      }

      final destination = PortalNavigationPolicy.privacyReturnUrl(
        currentUrl,
        _lastPortalUrl,
      );

      if (destination == null) {
        return;
      }

      _documentEpoch.invalidate();

      await web.loadRequest(Uri.parse(destination));
    } catch (_) {
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(content: Text('Portala donulemedi. Tekrar deneyin.')),
        );
      }
    } finally {
      _returningToPortal = false;
    }
  }

  @override
  Widget build(BuildContext context) {
    return PopScope<Object?>(
      canPop: false,
      onPopInvokedWithResult: (didPop, _) async {
        if (!didPop) {
          await _returnFromPrivacy();
        }
      },
      child: Scaffold(
        backgroundColor: const Color(0xFFF7F5ED),
        body: SafeArea(
          child: failed
              ? const Center(child: Text('Web portal unavailable.'))
              : controller == null
              ? const Center(child: CircularProgressIndicator())
              : WebViewWidget(controller: controller!),
        ),
      ),
    );
  }
}
