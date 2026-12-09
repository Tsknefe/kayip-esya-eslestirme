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

  test('unsupported result can be discarded without staging', () async {
    final folder = await Directory(join(root.path, uuid)).create();
    final source = await File(join(folder.path, 'picked.gif'))
        .writeAsBytes([1]);
    expect(await cache.stage(source.path), isNull);
    await cache.discardPickerResult(source.path);
    expect(await source.exists(), isFalse);
  });
}
