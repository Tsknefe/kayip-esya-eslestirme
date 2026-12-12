import 'portal_navigation_policy.dart';

/// Invalidates asynchronous photo selections when the WebView document changes.
class PortalDocumentEpoch {
  int _generation = 0;

  int capture() => _generation;

  void invalidate() {
    _generation++;
  }

  bool isCurrent(int captured) => captured == _generation;

  bool allowsSelection(
    int captured, {
    required String? originalUrl,
    required String? currentUrl,
  }) {
    return isCurrent(captured) &&
        originalUrl == currentUrl &&
        PortalNavigationPolicy.allowsPhotoAccess(currentUrl);
  }
}
