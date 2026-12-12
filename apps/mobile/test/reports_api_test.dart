import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:kayip_esya_mobile/api/reports_api.dart';

void main() {
  test('Empty report list is valid', () {
    expect(decodeReports('[]'), isEmpty);
  });

  test('Lost and found reports are decoded', () {
    final report = {
      'id': 'synthetic-1',
      'title': 'Test ruler',
      'reportType': 'Lost',
      'status': 'Active',
      'category': 'Stationery',
      'description': '',
      'locationText': 'Library',
      'color': 'Grey',
      'brand': null,
      'isHidden': false,
    };

    final reports = decodeReports(
      jsonEncode([
        report,
        {
          ...report,
          'id': 'synthetic-2',
          'reportType': 'Found',
          'isHidden': true,
        },
      ]),
    );

    expect(reports.length, 2);
    expect(reports.first.reportType, 'Lost');
    expect(reports.last.reportType, 'Found');
    expect(reports.last.isHidden, isTrue);
  });

  test('Invalid response shape is rejected', () {
    expect(() => decodeReports('{}'), throwsFormatException);
  });
}
