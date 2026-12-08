import 'dart:convert';
import 'dart:io';

import 'package:flutter/foundation.dart';

import 'auth_api.dart';

class ReportsException implements Exception {
  final bool unauthorized;

  const ReportsException({this.unauthorized = false});
}

class MobileReport {
  final String id;
  final String title;
  final String reportType;
  final String status;
  final String category;
  final String description;
  final String locationText;
  final String? color;
  final String? brand;
  final bool isHidden;

  const MobileReport({
    required this.id,
    required this.title,
    required this.reportType,
    required this.status,
    required this.category,
    required this.description,
    required this.locationText,
    required this.color,
    required this.brand,
    required this.isHidden,
  });

  factory MobileReport.fromJson(Map<String, dynamic> json) {
    final type = json['reportType'] as String;
    final status = json['status'] as String;

    if (!['Lost', 'Found'].contains(type) ||
        !['Active', 'Resolved', 'Cancelled'].contains(status)) {
      throw const FormatException('Invalid report');
    }

    return MobileReport(
      id: json['id'] as String,
      title: json['title'] as String,
      reportType: type,
      status: status,
      category: json['category'] as String,
      description: json['description'] as String,
      locationText: json['locationText'] as String,
      color: json['color'] as String?,
      brand: json['brand'] as String?,
      isHidden: json['isHidden'] as bool? ?? false,
    );
  }
}

List<MobileReport> decodeReports(String body) {
  final data = jsonDecode(body);

  if (data is! List || data.length > 100) {
    throw const FormatException('Invalid report list');
  }

  return List.unmodifiable(
    data.map((item) => MobileReport.fromJson(item as Map<String, dynamic>)),
  );
}

class ReportsApi {
  Future<List<MobileReport>> mine(UserSession session) async {
    if (!kDebugMode) {
      throw const ReportsException();
    }

    if (!session.expiresAt.isAfter(DateTime.now())) {
      throw const ReportsException(unauthorized: true);
    }

    final client = HttpClient()
      ..connectionTimeout = const Duration(seconds: 8)
      ..findProxy = (_) => 'DIRECT';

    try {
      return await fetch(client, session).timeout(const Duration(seconds: 20));
    } finally {
      client.close(force: true);
    }
  }

  Future<List<MobileReport>> fetch(
    HttpClient client,
    UserSession session,
  ) async {
    final request = await client.getUrl(
      Uri.http('${AuthApi.host}:${AuthApi.port}', '/api/v1/reports/mine'),
    );

    request.followRedirects = false;

    request.headers.set(
      HttpHeaders.authorizationHeader,
      'Bearer ${session.accessToken}',
    );

    final response = await request.close();

    if (response.statusCode == 401) {
      throw const ReportsException(unauthorized: true);
    }

    if (response.statusCode != 200) {
      throw const ReportsException();
    }

    final bytes = <int>[];

    await for (final chunk in response) {
      if (bytes.length + chunk.length > 2 * 1024 * 1024) {
        throw const FormatException('Response too large');
      }

      bytes.addAll(chunk);
    }

    return decodeReports(utf8.decode(bytes));
  }
}
