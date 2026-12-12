import 'dart:io';
import 'dart:math';

/// Owns only temporary copies returned by the Android image picker.
class PhotoTransferCache {
  PhotoTransferCache._(this.root, this.staging);

  final Directory root;
  final Directory staging;
  final Set<String> _issued = {};

  static const int maxPhotoBytes = 5 * 1024 * 1024;
  static final _uuid =
      r'[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}';
  static final _folder = RegExp('^$_uuid\$', caseSensitive: false);
  static final _camera = RegExp(
    '^$_uuid[0-9]*\\.[a-z0-9]{1,10}\$',
    caseSensitive: false,
  );
  static final _token = RegExp(r'^ke-[0-9a-f]{32}\.(jpg|jpeg|png|webp)$');
  static final _extension = RegExp(
    r'\.(jpg|jpeg|png|webp)$',
    caseSensitive: false,
  );
  static String _join(String a, String b) => '$a${Platform.pathSeparator}$b';

  static Future<PhotoTransferCache> open(Directory cacheRoot) async {
    final root = Directory(await cacheRoot.resolveSymbolicLinks());
    final staging = Directory(_join(root.path, 'kayip-photo-transfer-v1'));
    final type = await FileSystemEntity.type(staging.path, followLinks: false);
    if (type == FileSystemEntityType.notFound) {
      await staging.create();
    } else if (type != FileSystemEntityType.directory) {
      throw StateError('Invalid photo staging directory.');
    }
    final cache = PhotoTransferCache._(root, staging);
    await cache._checkStaging();
    // Previous process no longer has a WebView file selection to complete.
    await for (final entry in staging.list(followLinks: false)) {
      final name = entry.path.split(Platform.pathSeparator).last;
      if (entry is File && _token.hasMatch(name)) {
        await cache._deleteStaged(name);
      }
    }
    return cache;
  }

  Future<void> _checkStaging() async {
    if (await FileSystemEntity.type(staging.path, followLinks: false) !=
            FileSystemEntityType.directory ||
        await staging.resolveSymbolicLinks() != staging.path) {
      throw StateError('Invalid photo staging directory.');
    }
  }

  // This method receives a path from ImagePicker, never from JavaScript.
  Future<File?> _ownedPickerFile(String path) async {
    final source = File(path);
    if (!source.isAbsolute ||
        await FileSystemEntity.type(path, followLinks: false) !=
            FileSystemEntityType.file) {
      return null;
    }
    final canonical = await source.resolveSymbolicLinks();
    final prefix = '${root.path}${Platform.pathSeparator}';
    if (!canonical.startsWith(prefix)) return null;
    final relative = canonical
        .substring(prefix.length)
        .split(Platform.pathSeparator);
    final allowed =
        (relative.length == 1 && _camera.hasMatch(relative.first)) ||
        (relative.length == 2 && _folder.hasMatch(relative.first));
    return allowed ? File(canonical) : null;
  }

  Future<void> discardPickerResult(String path) async {
    final file = await _ownedPickerFile(path);
    if (file != null) await file.delete();
  }

  Future<File?> stage(String path) async {
    final source = await _ownedPickerFile(path);
    if (source == null) return null;
    final extension = _extension
        .firstMatch(source.path)
        ?.group(0)
        ?.toLowerCase();
    if (extension == null) return null;
    // Match the portal upload limit before handing a cached file to WebView.
    final length = await source.length();
    if (length <= 0 || length > maxPhotoBytes) return null;
    await _checkStaging();
    final random = Random.secure();
    String name;
    String destination;
    do {
      final id = List.generate(
        16,
        (_) => random.nextInt(256).toRadixString(16).padLeft(2, '0'),
      ).join();
      name = 'ke-$id$extension';
      destination = _join(staging.path, name);
    } while (await FileSystemEntity.type(destination, followLinks: false) !=
        FileSystemEntityType.notFound);
    // Rename within the app cache: do not create a second image copy.
    final staged = await source.rename(destination);
    _issued.add(name);
    return staged;
  }

  Future<void> _deleteStaged(String name) async {
    if (!_token.hasMatch(name)) return;
    await _checkStaging();
    final file = File(_join(staging.path, name));
    final type = await FileSystemEntity.type(file.path, followLinks: false);
    if (type == FileSystemEntityType.notFound) return;
    if (type != FileSystemEntityType.file ||
        await file.resolveSymbolicLinks() != file.path) {
      throw StateError('Invalid staged photo.');
    }
    await file.delete();
  }

  /// JS can release a known opaque name, never specify a filesystem path.
  Future<void> release(String name) async {
    // Consume the capability before the first asynchronous operation.
    if (!_token.hasMatch(name) || !_issued.remove(name)) return;

    try {
      await _deleteStaged(name);
    } catch (_) {
      // Preserve retry capability if filesystem cleanup fails.
      _issued.add(name);
      rethrow;
    }
  }
}
