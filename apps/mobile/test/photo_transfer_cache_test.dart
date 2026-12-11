import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:kayip_esya_mobile/photo_transfer_cache.dart';

void main() {
  late Directory sandbox;
  late Directory root;
  late PhotoTransferCache cache;
  const uuid = '12345678-1234-4321-abcd-123456789abc';
  String join(String a, String b) => '$a${Platform.pathSeparator}$b';

  setUp(() async {
    sandbox = await Directory.systemTemp.createTemp('kayip-photo-test-');
    root = await Directory(join(sandbox.path, 'cache')).create();
    cache = await PhotoTransferCache.open(root);
  });
  tearDown(() async {
    await sandbox.delete(recursive: true);
  });

  test(
    'camera result is moved, only a known opaque name can release it',
    () async {
      final source = await File(join(root.path, '${uuid}123.jpg'))
          .writeAsBytes([1, 2, 3]);
      final staged = (await cache.stage(source.path))!;
      expect(await source.exists(), isFalse);
      expect(await staged.readAsBytes(), [1, 2, 3]);
      await cache.release(staged.path);
      expect(await staged.exists(), isTrue);
      await cache.release(staged.uri.pathSegments.last);
      expect(await staged.exists(), isFalse);
      await cache.release(staged.uri.pathSegments.last);
    },
  );

  test('gallery original and unrelated cache files are preserved', () async {
    final original = await File(join(sandbox.path, 'original.png'))
        .writeAsBytes([4]);
    final unrelated = await File(join(root.path, 'unrelated.png'))
        .writeAsBytes([5]);
    final pickerFolder = await Directory(join(root.path, uuid)).create();
    final copy = await original.copy(join(pickerFolder.path, 'original.png'));
    expect(await cache.stage(original.path), isNull);
    expect(await cache.stage(unrelated.path), isNull);
    await cache.discardPickerResult(original.path);
    await cache.discardPickerResult(unrelated.path);
    final staged = (await cache.stage(copy.path))!;
    await cache.release(staged.uri.pathSegments.last);
    expect(await original.readAsBytes(), [4]);
    expect(await unrelated.readAsBytes(), [5]);
    expect(await copy.exists(), isFalse);
  });

  test('restart removes only previously staged files', () async {
    final source = await File(join(root.path, '${uuid}456.jpg'))
        .writeAsBytes([1]);
    final staged = (await cache.stage(source.path))!;
    final unrelated = await File(join(cache.staging.path, 'unrelated.txt'))
        .writeAsString('keep');
    await PhotoTransferCache.open(root);
    expect(await staged.exists(), isFalse);
    expect(await unrelated.readAsString(), 'keep');
  });

  test('concurrent release requests consume a token only once', () async {
    final source = await File(join(root.path, '${uuid}789.jpg'))
        .writeAsBytes([1, 2, 3]);

    final staged = (await cache.stage(source.path))!;
    final token = staged.uri.pathSegments.last;

    await Future.wait(List.generate(32, (_) => cache.release(token)));

    expect(await staged.exists(), isFalse);

    // A consumed token must not delete a replacement file.
    await staged.writeAsBytes([9, 8, 7]);

    await Future.wait(List.generate(32, (_) => cache.release(token)));

    expect(await staged.readAsBytes(), [9, 8, 7]);
  });

  test('unissued valid token cannot delete an existing file', () async {
    const token = 'ke-00000000000000000000000000000000.jpg';
    final sentinel = await File(join(cache.staging.path, token))
        .writeAsBytes([4, 5, 6]);

    await cache.release(token);

    expect(await sentinel.readAsBytes(), [4, 5, 6]);
  });

  test('failed cleanup preserves capability for a safe retry', () async {
    final source = await File(join(root.path, '${uuid}987.jpg'))
        .writeAsBytes([1, 2, 3]);

    final staged = (await cache.stage(source.path))!;
    final token = staged.uri.pathSegments.last;

    // Replace only the synthetic test file with a directory.
    await staged.delete();

    final blocker = await Directory(staged.path).create();

    await expectLater(cache.release(token), throwsA(isA<StateError>()));

    expect(await blocker.exists(), isTrue);

    // Restore a regular synthetic file and retry cleanup.
    await blocker.delete();
    await staged.writeAsBytes([7, 8, 9]);

    await cache.release(token);

    expect(await staged.exists(), isFalse);
  });

  test('startup removes orphaned files with supported token formats', () async {
    final orphans = <File>[];

    for (final ext in ['jpg', 'jpeg', 'png', 'webp']) {
      final file = await File(
        join(cache.staging.path, 'ke-0123456789abcdef0123456789abcdef.$ext'),
      ).writeAsBytes([1, 2, 3]);

      orphans.add(file);
    }

    await PhotoTransferCache.open(root);

    for (final file in orphans) {
      expect(await file.exists(), isFalse);
    }

    expect(await cache.staging.list().toList(), isEmpty);
  });

  test(
    'startup preserves unrelated files and never recurses into directories',
    () async {
      final preserved = <File>[];

      for (final name in [
        'unrelated.txt',
        'ke-invalid.jpg',
        'ke-00000000000000000000000000000000.gif',
        'ke-ABCDEF0123456789ABCDEF0123456789.jpg',
      ]) {
        final file = await File(join(cache.staging.path, name))
            .writeAsBytes([7, 8, 9]);

        preserved.add(file);
      }

      final directory = await Directory(
        join(cache.staging.path, 'ke-11111111111111111111111111111111.jpg'),
      ).create();

      final nested = await File(
        join(directory.path, 'ke-22222222222222222222222222222222.jpg'),
      ).writeAsBytes([4, 5, 6]);

      final outside = await File(
        join(root.path, 'ke-33333333333333333333333333333333.jpg'),
      ).writeAsBytes([10, 11, 12]);

      await PhotoTransferCache.open(root);

      for (final file in preserved) {
        expect(await file.readAsBytes(), [7, 8, 9]);
      }

      expect(await directory.exists(), isTrue);
      expect(await nested.readAsBytes(), [4, 5, 6]);
      expect(await outside.readAsBytes(), [10, 11, 12]);
    },
  );

  test('startup rejects a staging path that is a regular file', () async {
    final stagingPath = cache.staging.path;

    await cache.staging.delete();

    final blocker = await File(stagingPath).writeAsBytes([4, 5, 6]);

    await expectLater(
      PhotoTransferCache.open(root),
      throwsA(isA<StateError>()),
    );

    expect(await blocker.readAsBytes(), [4, 5, 6]);
  });

  test(
    'a new cache instance does not inherit old release capabilities',
    () async {
      final source = await File(join(root.path, '${uuid}654.jpg'))
          .writeAsBytes([1, 2, 3]);

      final staged = (await cache.stage(source.path))!;
      final token = staged.uri.pathSegments.last;

      final restarted = await PhotoTransferCache.open(root);

      expect(await staged.exists(), isFalse);

      // Recreate only a synthetic sentinel in the isolated test directory.
      await staged.writeAsBytes([9, 8, 7]);

      await restarted.release(token);

      expect(await staged.readAsBytes(), [9, 8, 7]);
    },
  );

  test('unsupported result can be discarded without staging', () async {
    final folder = await Directory(join(root.path, uuid)).create();
    final source = await File(join(folder.path, 'picked.gif'))
        .writeAsBytes([1]);
    expect(await cache.stage(source.path), isNull);
    await cache.discardPickerResult(source.path);
    expect(await source.exists(), isFalse);
  });
  test('empty and oversized picker copies are not staged', () async {
    final empty = await File(join(root.path, '${uuid}111.jpg')).create();
    final oversized = await File(join(root.path, '${uuid}222.jpg')).create();
    final handle = await oversized.open(mode: FileMode.write);
    try {
      await handle.truncate(PhotoTransferCache.maxPhotoBytes + 1);
    } finally {
      await handle.close();
    }

    expect(await cache.stage(empty.path), isNull);
    expect(await cache.stage(oversized.path), isNull);
    expect(await cache.staging.list().toList(), isEmpty);
    expect(await empty.exists(), isTrue);
    expect(await oversized.exists(), isTrue);

    await cache.discardPickerResult(empty.path);
    await cache.discardPickerResult(oversized.path);
    expect(await empty.exists(), isFalse);
    expect(await oversized.exists(), isFalse);
  });

  test('a picker copy at the upload size limit can be staged', () async {
    final source = await File(join(root.path, '${uuid}333.jpg')).create();
    final handle = await source.open(mode: FileMode.write);
    try {
      await handle.truncate(PhotoTransferCache.maxPhotoBytes);
    } finally {
      await handle.close();
    }
    final staged = (await cache.stage(source.path))!;
    expect(await staged.length(), PhotoTransferCache.maxPhotoBytes);
    expect(await source.exists(), isFalse);
    await cache.release(staged.uri.pathSegments.last);
    expect(await staged.exists(), isFalse);
  });
}
