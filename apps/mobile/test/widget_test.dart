import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:kayip_esya_mobile/main.dart';

void main() {
  testWidgets('Campus branding and account types', (tester) async {
    await tester.pumpWidget(const KayipEsyaApp());
    await tester.pumpAndSettle();

    expect(find.text('Kayıp Eşya'), findsOneWidget);
    expect(find.text('Normal kullanıcı'), findsOneWidget);
    expect(find.text('Öğrenci'), findsOneWidget);
    expect(find.text('Yönetici'), findsOneWidget);
    expect(find.text('Teslim noktası görevlisi'), findsOneWidget);
    expect(find.byType(Image), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets('Student mode changes login identifier', (tester) async {
    await tester.pumpWidget(const KayipEsyaApp());
    await tester.pumpAndSettle();

    final student = find.byKey(const ValueKey('mode-1'));
    await tester.ensureVisible(student);
    await tester.tap(student);
    await tester.pumpAndSettle();

    expect(find.text('Öğrenci girişi'), findsOneWidget);
    expect(find.text('Öğrenci numarası'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets('Student registration preview', (tester) async {
    await tester.pumpWidget(const KayipEsyaApp());
    await tester.pumpAndSettle();

    final student = find.byKey(const ValueKey('mode-1'));
    await tester.ensureVisible(student);
    await tester.tap(student);
    await tester.pumpAndSettle();

    final register = find.text('Kayıt ol');
    await tester.ensureVisible(register);
    await tester.tap(register);
    await tester.pumpAndSettle();

    expect(find.text('Öğrenci başvurusu'), findsOneWidget);
    expect(find.text('Ad soyad'), findsOneWidget);
    expect(find.text('Hesap oluştur'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });
}
