import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:flutter/foundation.dart';

class AuthException implements Exception {
  final String message;
  const AuthException(this.message);
}

class UserProfile {
  final String id;
  final String displayName;
  final bool isStudent;

  const UserProfile({
    required this.id,
    required this.displayName,
    required this.isStudent,
  });
}

class AuthApi {
  static const host = '127.0.0.1';
  static const port = 5087;

  Future<UserSession> login({
    required bool student,
    required String identifier,
    required String password,
  }) async {
    if (!kDebugMode) {
      throw const AuthException(
        'Yerel test baglantisi yayin surumunde kapali.',
      );
    }

    final client = HttpClient()
      ..connectionTimeout = const Duration(seconds: 8)
      ..findProxy = (_) => 'DIRECT';

    try {
      return await authenticate(
        client,
        student,
        identifier,
        password,
      ).timeout(const Duration(seconds: 20));
    } on TimeoutException {
      throw const AuthException('Sunucu zaman asimina ugradi.');
    } finally {
      client.close(force: true);
    }
  }

  Future<UserSession> authenticate(
    HttpClient client,
    bool student,
    String identifier,
    String password,
  ) async {
    final path = student ? '/api/v1/auth/student-token' : '/api/v1/auth/token';

    final request = await client.postUrl(Uri.http('$host:$port', path));

    request.followRedirects = false;
    request.headers.contentType = ContentType.json;

    request.write(
      jsonEncode({
        if (student) 'studentNumber': identifier else 'email': identifier,
        'password': password,
      }),
    );

    final response = await request.close();

    if (response.statusCode == 401) {
      throw const AuthException('Giris bilgileri gecersiz.');
    }

    if (response.statusCode == 429) {
      throw const AuthException(
        'Cok fazla giris denemesi. Daha sonra tekrar deneyin.',
      );
    }

    if (response.statusCode != 200) {
      throw const AuthException('Giris islemi tamamlanamadi.');
    }

    final data = jsonDecode(
      await response.transform(utf8.decoder).join(),
    ) as Map<String, dynamic>;

    final token = data['accessToken'];

    if (token is! String || token.isEmpty || data['tokenType'] != 'Bearer') {
      throw const AuthException('Gecersiz oturum yaniti.');
    }

    final profileRequest = await client.getUrl(
      Uri.http('$host:$port', '/api/v1/auth/me'),
    );

    profileRequest.followRedirects = false;
    profileRequest.headers.set(
      HttpHeaders.authorizationHeader,
      'Bearer $token',
    );

    final profileResponse = await profileRequest.close();

    if (profileResponse.statusCode != 200) {
      throw const AuthException('Kimlik dogrulanamadi.');
    }

    final profile = jsonDecode(
      await profileResponse.transform(utf8.decoder).join(),
    ) as Map<String, dynamic>;

    if (profile['id'] is! String ||
        profile['displayName'] is! String ||
        profile['isStudent'] != student) {
      throw const AuthException('Hesap turu dogrulanamadi.');
    }

    return UserSession(
      profile: UserProfile(
        id: profile['id'] as String,
        displayName: profile['displayName'] as String,
        isStudent: student,
      ),
      accessToken: token,
      expiresAt: sessionDeadline(token),
    );
  }
}

class UserSession {
  final UserProfile profile;
  final String accessToken;
  final DateTime expiresAt;

  const UserSession({
    required this.profile,
    required this.accessToken,
    required this.expiresAt,
  });
}

DateTime sessionDeadline(String token) {
  try {
    final parts = token.split('.');
    if (parts.length != 3) {
      throw const FormatException();
    }

    final payload = jsonDecode(
      utf8.decode(base64Url.decode(base64Url.normalize(parts[1]))),
    ) as Map<String, dynamic>;

    final exp = payload['exp'];

    if (exp is! int) {
      throw const FormatException();
    }

    final expiry = DateTime.fromMillisecondsSinceEpoch(exp * 1000, isUtc: true);

    final now = DateTime.now().toUtc();

    if (!expiry.isAfter(now)) {
      throw const FormatException();
    }

    final localLimit = now.add(const Duration(minutes: 45));

    return expiry.isBefore(localLimit) ? expiry : localLimit;
  } catch (_) {
    throw const AuthException('Gecersiz oturum suresi.');
  }
}
