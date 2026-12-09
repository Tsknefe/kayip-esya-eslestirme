import 'dart:async';

import 'package:flutter_test/flutter_test.dart';
import 'package:kayip_esya_mobile/portal_document_epoch.dart';

void main() {
  const student = 'http://127.0.0.1:5173/user-portal/?mode=student';
  const staff = 'http://127.0.0.1:5173/user-portal/?mode=staff';
  const privacy = 'http://127.0.0.1:5173/user-portal/gizlilik-taslagi.html';

  late PortalDocumentEpoch epoch;

  setUp(() {
    epoch = PortalDocumentEpoch();
  });

  test('unchanged document permits its own photo selection', () {
    final captured = epoch.capture();

    expect(
      epoch.allowsSelection(
        captured,
        originalUrl: student,
        currentUrl: student,
      ),
      isTrue,
    );
  });

  test('same URL reload invalidates an earlier photo selection', () {
    final captured = epoch.capture();

    epoch.invalidate();

    expect(
      epoch.allowsSelection(
        captured,
        originalUrl: student,
        currentUrl: student,
      ),
      isFalse,
    );
  });

  test('navigation away and back cannot revive an old selection', () {
    final captured = epoch.capture();

    epoch.invalidate();
    epoch.invalidate();

    expect(epoch.isCurrent(captured), isFalse);

    expect(
      epoch.allowsSelection(
        captured,
        originalUrl: student,
        currentUrl: student,
      ),
      isFalse,
    );
  });

  test('changed or unauthorized URLs cannot receive a photo', () {
    final captured = epoch.capture();

    for (final url in <String?>[
      staff,
      privacy,
      null,
      'about:blank',
      'https://example.invalid/',
    ]) {
      expect(
        epoch.allowsSelection(captured, originalUrl: student, currentUrl: url),
        isFalse,
      );
    }

    expect(
      epoch.allowsSelection(
        captured,
        originalUrl: privacy,
        currentUrl: privacy,
      ),
      isFalse,
    );
  });

  test('pending asynchronous selection rejects a stale document', () async {
    final captured = epoch.capture();
    final picker = Completer<void>();

    final pending = () async {
      await picker.future;

      return epoch.allowsSelection(
        captured,
        originalUrl: student,
        currentUrl: student,
      );
    }();

    epoch.invalidate();
    picker.complete();

    expect(await pending, isFalse);
  });

  test('new document can start a fresh independent selection', () {
    final previous = epoch.capture();

    epoch.invalidate();

    final fresh = epoch.capture();

    expect(epoch.isCurrent(previous), isFalse);
    expect(epoch.isCurrent(fresh), isTrue);

    expect(
      epoch.allowsSelection(fresh, originalUrl: student, currentUrl: student),
      isTrue,
    );
  });
}
