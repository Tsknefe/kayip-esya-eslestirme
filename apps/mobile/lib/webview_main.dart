import 'package:flutter/material.dart' as material;
import 'package:image_picker/image_picker.dart';
import 'package:webview_flutter_android/webview_flutter_android.dart';

import 'dart:io';

import 'package:flutter/foundation.dart';
import 'package:material_ui/material_ui.dart';
import 'package:webview_flutter/webview_flutter.dart';

void main() {
  WidgetsFlutterBinding.ensureInitialized();

  runApp(
    const MaterialApp(
      debugShowCheckedModeBanner: false,
      home: kDebugMode
          ? PopScope<Object?>(canPop: false, child: PortalWebView())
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
      final web = WebViewController();

      final platform = web.platform;

      if (platform is AndroidWebViewController) {
        await platform.setOnShowFileSelector((params) async {
          try {
            final current = Uri.tryParse(await web.currentUrl() ?? '');

            if (current == null ||
                current.scheme != 'http' ||
                current.host != '127.0.0.1' ||
                current.port != 5173 ||
                current.userInfo.isNotEmpty ||
                !current.path.startsWith('/user-portal/')) {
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

            if (!mounted) return <String>[];

            final source = await material.showDialog<ImageSource>(
              context: context,
              builder: (dialogContext) => material.SimpleDialog(
                title: const material.Text("Foto\u011fraf ekle"),
                children: [
                  material.SimpleDialogOption(
                    onPressed: () =>
                        material.Navigator.of(dialogContext)
                            .pop(ImageSource.camera),
                    child: const material.ListTile(
                      leading: material.Icon(
                        material.Icons.camera_alt_outlined,
                      ),
                      title: material.Text("Foto\u011fraf \u00e7ek"),
                      subtitle: material.Text(
                        "Cihaz\u0131n kameras\u0131n\u0131 kullan",
                      ),
                    ),
                  ),
                  material.SimpleDialogOption(
                    onPressed: () =>
                        material.Navigator.of(dialogContext)
                            .pop(ImageSource.gallery),
                    child: const material.ListTile(
                      leading: material.Icon(
                        material.Icons.photo_library_outlined,
                      ),
                      title: material.Text("Galeriden se\u00e7"),
                      subtitle: material.Text(
                        "Mevcut bir foto\u011fraf\u0131 kullan",
                      ),
                    ),
                  ),
                  material.SimpleDialogOption(
                    onPressed: () => material.Navigator.of(dialogContext).pop(),
                    child: const material.Text("Vazge\u00e7"),
                  ),
                ],
              ),
            );

            if (source == null || !mounted) return <String>[];

            final file = await ImagePicker().pickImage(source: source);

            final latest = Uri.tryParse(await web.currentUrl() ?? "");
            if (latest != current) return <String>[];

            if (file == null || !mounted) {
              return <String>[];
            }

            final path = file.path.toLowerCase();

            if (!path.endsWith('.jpg') &&
                !path.endsWith('.jpeg') &&
                !path.endsWith('.png') &&
                !path.endsWith('.webp')) {
              return <String>[];
            }

            return <String>[Uri.file(file.path).toString()];
          } catch (_) {
            debugPrint('Photo selection failed.');
            return <String>[];
          }
        });
      }

      await web.setJavaScriptMode(JavaScriptMode.unrestricted);

      await web.setBackgroundColor(const Color(0xFFF7F5ED));

      await web.setNavigationDelegate(
        NavigationDelegate(
          onNavigationRequest: (request) {
            final uri = Uri.tryParse(request.url);

            final allowed =
                uri != null &&
                uri.scheme == 'http' &&
                uri.host == '127.0.0.1' &&
                uri.port == 5173 &&
                uri.userInfo.isEmpty;

            return allowed
                ? NavigationDecision.navigate
                : NavigationDecision.prevent;
          },
          onWebResourceError: (error) {
            if (mounted && error.isForMainFrame == true) {
              setState(() => failed = true);
            }
          },
        ),
      );

      if (!mounted) return;

      setState(() => controller = web);

      await web.loadRequest(portal);
    } catch (_) {
      if (mounted) setState(() => failed = true);
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      backgroundColor: const Color(0xFFF7F5ED),
      body: SafeArea(
        child: failed
            ? const Center(child: Text('Web portal unavailable.'))
            : controller == null
            ? const Center(child: CircularProgressIndicator())
            : WebViewWidget(controller: controller!),
      ),
    );
  }
}
