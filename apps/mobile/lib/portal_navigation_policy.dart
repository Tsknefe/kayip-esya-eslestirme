/// Allow only explicitly reviewed development portal documents.
class PortalNavigationPolicy {
  static const origin = 'http://127.0.0.1:5173';

  static final _portal = RegExp(
    r'^http://127\.0\.0\.1:5173/user-portal/(?:index\.html)?'
    r'(?:\?mode=(?:student|staff))?(?:#main-content)?$',
  );

  static const _privacyPage = '$origin/user-portal/gizlilik-taslagi.html';

  static String? privacyReturnUrl(String? currentUrl, String? lastPortalUrl) {
    if (currentUrl != _privacyPage) {
      return null;
    }

    return allowsPhotoAccess(lastPortalUrl)
        ? lastPortalUrl
        : '$origin/user-portal/';
  }

  static bool allowsPhotoAccess(String? url) {
    if (url == null) return false;

    final match = _portal.matchAsPrefix(url);

    return match != null && match.end == url.length;
  }

  static bool allowsNavigation(String? url, {required bool isMainFrame}) {
    if (!isMainFrame) return false;

    return allowsPhotoAccess(url) || url == _privacyPage;
  }
}
