import 'dart:typed_data';
import 'package:flutter_test/flutter_test.dart';
import 'package:mobile/core/utils/string_utils.dart';

void main() {
  group('Email Masking and Certificate Download Tests', () {
    test('maskEmail handles empty local part and short emails safely', () {
      expect(StringUtils.maskEmail('@domain.com'), '@domain.com');
      expect(StringUtils.maskEmail('a@b.com'), 'a*@b.com');
      expect(StringUtils.maskEmail('ab@b.com'), 'a*@b.com');
      expect(StringUtils.maskEmail('ahmed@edulab.com'), 'ah***@edulab.com');
      expect(StringUtils.maskEmail('invalid'), 'invalid');
    });

    test('PDF magic header detection distinguishes PDF from PNG bytes', () {
      final pdfHeader = Uint8List.fromList([0x25, 0x50, 0x44, 0x46, 0x2D]);
      final pngHeader = Uint8List.fromList([0x89, 0x50, 0x4E, 0x47, 0x0D]);

      bool isPdf(Uint8List bytes) =>
          bytes.length >= 4 &&
          bytes[0] == 0x25 &&
          bytes[1] == 0x50 &&
          bytes[2] == 0x44 &&
          bytes[3] == 0x46;

      expect(isPdf(pdfHeader), isTrue);
      expect(isPdf(pngHeader), isFalse);
    });
  });
}
