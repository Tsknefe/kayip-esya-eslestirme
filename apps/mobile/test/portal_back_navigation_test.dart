import 'package:flutter_test/flutter_test.dart';
import 'package:kayip_esya_mobile/portal_navigation_policy.dart';

void main() {
  const origin = PortalNavigationPolicy.origin;
  const privacy = '$origin/user-portal/gizlilik-taslagi.html';
  const student = '$origin/user-portal/?mode=student';
  const staff = '$origin/user-portal/?mode=staff';
  const home = '$origin/user-portal/';

  test('privacy back navigation preserves student mode', () {
    expect(PortalNavigationPolicy.privacyReturnUrl(privacy, student), student);
  });

  test('privacy back navigation preserves staff mode', () {
    expect(PortalNavigationPolicy.privacyReturnUrl(privacy, staff), staff);
  });

  test('missing or untrusted history falls back to safe portal', () {
    for (final previous in <String?>[
      null,
      '',
      privacy,
      'about:blank',
      'https://example.invalid/',
      '$origin/user-portal/?mode=admin',
      '$origin/admin/',
      '$origin/user-portal/unknown.html',
    ]) {
      final destination = PortalNavigationPolicy.privacyReturnUrl(
        privacy,
        previous,
      );

      expect(destination, home);
      expect(PortalNavigationPolicy.allowsPhotoAccess(destination), isTrue);
    }
  });

  test('back handler does not redirect unrelated documents', () {
    for (final current in <String?>[
      null,
      home,
      student,
      staff,
      'about:blank',
      'https://example.invalid/',
      '$privacy?unexpected=1',
    ]) {
      expect(PortalNavigationPolicy.privacyReturnUrl(current, student), isNull);
    }
  });
}
