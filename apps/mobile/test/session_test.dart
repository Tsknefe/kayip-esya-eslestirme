import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

import 'package:kayip_esya_mobile/api/auth_api.dart';
import 'package:kayip_esya_mobile/home_page.dart';

String testToken(DateTime expiry) {
  final payload = base64Url
      .encode(
        utf8.encode(jsonEncode({'exp': expiry.millisecondsSinceEpoch ~/ 1000})),
      )
      .replaceAll('=', '');

  return 'header.$payload.signature';
}

UserSession testSession(Duration duration) {
  return UserSession(
    profile: const UserProfile(
      id: 'synthetic-test-user',
      displayName: 'Synthetic Student',
      isStudent: true,
    ),
    accessToken: 'synthetic-token',
    expiresAt: DateTime.now().add(duration),
  );
}

void main() {
  test('Session is capped at 45 minutes', () {
    final before = DateTime.now().toUtc();

    final deadline = sessionDeadline(
      testToken(before.add(const Duration(hours: 2))),
    );

    final after = DateTime.now().toUtc();

    expect(deadline.isBefore(before.add(const Duration(minutes: 45))), isFalse);

    expect(deadline.isAfter(after.add(const Duration(minutes: 45))), isFalse);
  });

  test('Earlier JWT expiry takes precedence', () {
    final expiry = DateTime.now().toUtc().add(const Duration(minutes: 10));

    final deadline = sessionDeadline(testToken(expiry));

    expect(
      deadline.millisecondsSinceEpoch ~/ 1000,
      expiry.millisecondsSinceEpoch ~/ 1000,
    );
  });

  test('Expired JWT is rejected', () {
    final token = testToken(
      DateTime.now().subtract(const Duration(minutes: 1)),
    );

    expect(() => sessionDeadline(token), throwsA(isA<AuthException>()));
  });

  test('Malformed JWT is rejected', () {
    expect(
      () => sessionDeadline('invalid-token'),
      throwsA(isA<AuthException>()),
    );
  });

  testWidgets('Logout ends session once', (tester) async {
    var logoutCount = 0;

    await tester.pumpWidget(
      MaterialApp(
        home: HomePage(
          session: testSession(const Duration(minutes: 10)),
          onLogout: () => logoutCount++,
          loadReports: () async => [],
        ),
      ),
    );

    await tester.pumpAndSettle();

    await tester.tap(find.byKey(const ValueKey('logout')));
    await tester.pump();

    expect(logoutCount, 1);

    await tester.tap(find.byKey(const ValueKey('logout')));
    await tester.pump();

    expect(logoutCount, 1);

    await tester.pumpWidget(const SizedBox.shrink());
  });

  testWidgets('Session expiry triggers logout', (tester) async {
    var logoutCount = 0;

    await tester.pumpWidget(
      MaterialApp(
        home: HomePage(
          session: testSession(const Duration(seconds: 2)),
          onLogout: () => logoutCount++,
          loadReports: () async => [],
        ),
      ),
    );

    await tester.pump(const Duration(seconds: 3));

    expect(logoutCount, 1);

    await tester.pumpWidget(const SizedBox.shrink());
  });
}
