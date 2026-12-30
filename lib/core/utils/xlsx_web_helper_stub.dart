import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:flutter/services.dart';

const _channel = MethodChannel('com.drvotech.jadwalak/xlsx');

Future<({String fileName, String base64})?> pickXlsxFile() async {
  if (!Platform.isAndroid) return null;
  final result = await _channel.invokeMapMethod<String, Object?>('pick');
  if (result == null) return null;
  return (
    fileName: result['fileName'] as String,
    base64: base64Encode(result['bytes'] as Uint8List),
  );
}

Future<bool> downloadXlsxBytes(Uint8List bytes, String fileName) async {
  if (!Platform.isAndroid) return false;
  return await _channel.invokeMethod<bool>('save', {
        'fileName': fileName,
        'bytes': bytes,
      }) ??
      false;
}
