import 'dart:typed_data';

import 'xlsx_web_helper_stub.dart'
    if (dart.library.js_interop) 'xlsx_web_helper_web.dart' as impl;

Future<({String fileName, String base64})?> pickXlsxFile() => impl.pickXlsxFile();

Future<bool> downloadXlsxBytes(Uint8List bytes, String fileName) =>
    impl.downloadXlsxBytes(bytes, fileName);
