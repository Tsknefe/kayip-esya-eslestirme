import 'package:flutter_test/flutter_test.dart';
import 'package:kayip_esya_mobile/portal_navigation_policy.dart';

void main() {
  const origin = PortalNavigationPolicy.origin;

  bool navigate(String? url, {bool main = true}) =>
      PortalNavigationPolicy.allowsNavigation(url, isMainFrame: main);

  test('reviewed portal documents remain accessible', () {
    for (final path in [
      '/user-portal/',
      '/user-portal/?mode=student',
      '/user-portal/?mode=staff',
      '/user-portal/index.html',
      '/user-portal/index.html?mode=student',
      '/user-portal/?mode=student#main-content',
      '/user-portal/#main-content',
    ]) {
      expect(navigate(origin + path), isTrue, reason: path);
      expect(PortalNavigationPolicy.allowsPhotoAccess(origin + path), isTrue);
    }
  });

  test('privacy document cannot access photo capabilities', () {
    const url = '$origin/user-portal/gizlilik-taslagi.html';

    expect(navigate(url), isTrue);
    expect(PortalNavigationPolicy.allowsPhotoAccess(url), isFalse);
  });

  test('unreviewed local documents are rejected', () {
    for (final path in [
      '/',
      '/admin/',
      '/user-portal-other/',
      '/user-portal/unknown.html',
      '/user-portal/app.js',
      '/user-portal/../',
      '/user-portal/%2e%2e/',
      '/user-portal/%2findex.html',
      '/user-portal/?mode=admin',
      '/user-portal/?mode=student&mode=staff',
      '/user-portal/?other=1',
      '/user-portal/#unexpected',
    ]) {
      expect(navigate(origin + path), isFalse, reason: path);
      expect(PortalNavigationPolicy.allowsPhotoAccess(origin + path), isFalse);
    }
  });

  test('foreign and malformed URLs are rejected', () {
    for (final url in <String?>[
      null,
      '',
      'about:blank',
      'file:///data/test.html',
      'data:text/html,test',
      'javascript:void(0)',
      'https://127.0.0.1:5173/user-portal/',
      'http://127.0.0.1:5087/user-portal/',
      'http://localhost:5173/user-portal/',
      'http://user@127.0.0.1:5173/user-portal/',
      'http://127.0.0.1.example.invalid:5173/user-portal/',
      '$origin/user-portal/\n',
    ]) {
      expect(navigate(url), isFalse, reason: url);
      expect(PortalNavigationPolicy.allowsPhotoAccess(url), isFalse);
    }
  });

  test('subframe navigation is rejected by the delegate policy', () {
    expect(navigate('$origin/user-portal/', main: false), isFalse);
    expect(
      navigate('$origin/user-portal/gizlilik-taslagi.html', main: false),
      isFalse,
    );
  });
}
