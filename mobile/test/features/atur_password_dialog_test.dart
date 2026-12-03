import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intl/date_symbol_data_local.dart';
import 'package:upnvj_suruh/app.dart';
import 'package:upnvj_suruh/data/fake/fake_auth_repository.dart';
import 'package:upnvj_suruh/data/fake/fake_order_repository.dart';
import 'package:upnvj_suruh/data/fake/seed_data.dart';
import 'package:upnvj_suruh/core/providers/repository_providers.dart';

import '../support/tiruan.dart';

/// Mengatur atau mengganti password sendiri lewat Pengaturan. Akun yang sudah
/// punya password harus memasukkan password lamanya; tidak ada kode OTP.
///
/// Diuji lewat aplikasi utuh dari layar Pengaturan, bukan `AturPasswordDialog`
/// sendirian, mengikuti alasan yang sama dengan
/// `ganti_nomor_hp_dialog_test.dart`: yang paling mungkin salah adalah
/// sambungannya ke `authRepositoryProvider` yang sama dengan yang menonton
/// `userAktifProvider`, bukan isi dialognya sendiri.
void main() {
  setUpAll(() async {
    await initializeDateFormatting('id_ID');
  });

  setUp(() {
    final view = TestWidgetsFlutterBinding.ensureInitialized()
        .platformDispatcher
        .views
        .first;
    view.physicalSize = const Size(1000, 2400);
    view.devicePixelRatio = 1;
  });

  tearDown(() {
    final view = TestWidgetsFlutterBinding.ensureInitialized()
        .platformDispatcher
        .views
        .first;
    view.resetPhysicalSize();
    view.resetDevicePixelRatio();
  });

  Future<FakeAuthRepository> bukaDialog(
    WidgetTester tester, {
    bool punyaPassword = false,
  }) async {
    final authRepo = FakeAuthRepository(
      userAwal: SeedData.klien.copyWith(punyaPassword: punyaPassword),
    );
    addTearDown(authRepo.dispose);
    final orderRepo = FakeOrderRepository(pemanggil: () => SeedData.klien.id);
    addTearDown(orderRepo.dispose);

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          sumberTiruan,
          authRepositoryProvider.overrideWith((ref) => authRepo),
          orderRepositoryProvider.overrideWith((ref) => orderRepo),
        ],
        child: const UpnvjSuruhApp(),
      ),
    );
    await tester.pumpAndSettle();

    await tester.tap(find.byTooltip('Profil'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Pengaturan'));
    await tester.pumpAndSettle();
    await tester.tap(find.widgetWithText(ListTile, 'Password'));
    await tester.pumpAndSettle();

    return authRepo;
  }

  const passwordBaru = 'sandiAmanBaru123';

  Future<void> isi(WidgetTester tester, String label, String nilai) =>
      tester.enterText(find.widgetWithText(TextFormField, label), nilai);

  Future<void> simpan(WidgetTester tester) async {
    await tester.tap(find.widgetWithText(FilledButton, 'Simpan'));
    await tester.pump();
    await tester.pump(const Duration(milliseconds: 400));
    await tester.pumpAndSettle();
  }

  testWidgets('akun tanpa password mengaturnya tanpa password lama', (
    tester,
  ) async {
    final authRepo = await bukaDialog(tester);
    expect(find.text('Atur password'), findsOneWidget);
    expect(find.widgetWithText(TextFormField, 'Password lama'), findsNothing);
    expect(find.textContaining('kode'), findsNothing);

    await isi(tester, 'Password baru', passwordBaru);
    await isi(tester, 'Ulangi password baru', passwordBaru);
    await simpan(tester);

    expect(find.byType(AlertDialog), findsNothing);
    expect(authRepo.userAktif?.punyaPassword, isTrue);

    // Judul dialog berikutnya sudah berubah jadi "Ganti password" dan meminta
    // password lama -- bukti kartunya sungguhan membaca `punyaPassword`.
    await tester.tap(find.widgetWithText(ListTile, 'Password'));
    await tester.pumpAndSettle();
    expect(find.text('Ganti password'), findsOneWidget);
    expect(find.widgetWithText(TextFormField, 'Password lama'), findsOneWidget);
  });

  testWidgets('mengganti password dengan password lama yang benar', (
    tester,
  ) async {
    final authRepo = await bukaDialog(tester, punyaPassword: true);

    await isi(tester, 'Password lama', FakeAuthRepository.passwordContoh);
    await isi(tester, 'Password baru', passwordBaru);
    await isi(tester, 'Ulangi password baru', passwordBaru);
    await simpan(tester);

    expect(find.byType(AlertDialog), findsNothing);

    // Password baru yang berlaku: keluar lalu masuk lagi dengannya.
    await tester.runAsync(() async {
      await authRepo.keluar();
      await authRepo.masuk(
        identitas: SeedData.klien.noHp,
        password: passwordBaru,
      );
    });
    expect(authRepo.userAktif?.id, SeedData.klien.id);
  });

  testWidgets('password lama yang salah menampilkan galat, dialog tetap', (
    tester,
  ) async {
    await bukaDialog(tester, punyaPassword: true);

    await isi(tester, 'Password lama', 'bukanIni123');
    await isi(tester, 'Password baru', passwordBaru);
    await isi(tester, 'Ulangi password baru', passwordBaru);
    await simpan(tester);

    expect(find.byType(AlertDialog), findsOneWidget);
    expect(find.textContaining('Password lama salah'), findsOneWidget);
  });

  testWidgets('password yang terlalu pendek ditolak sebelum ke server', (
    tester,
  ) async {
    await bukaDialog(tester);

    await isi(tester, 'Password baru', 'pendek');
    await isi(tester, 'Ulangi password baru', 'pendek');
    await tester.tap(find.widgetWithText(FilledButton, 'Simpan'));
    await tester.pump();

    // Ditolak validator lokal: tidak ada jeda jaringan yang harus ditunggu.
    expect(find.textContaining('Minimal'), findsOneWidget);
  });

  testWidgets('ulangan password yang berbeda ditolak', (tester) async {
    await bukaDialog(tester);

    await isi(tester, 'Password baru', passwordBaru);
    await isi(tester, 'Ulangi password baru', 'lainLagi12345');
    await tester.tap(find.widgetWithText(FilledButton, 'Simpan'));
    await tester.pump();

    expect(find.text('Password belum sama'), findsOneWidget);
  });

  testWidgets('batal tidak mengubah apa pun', (tester) async {
    final authRepo = await bukaDialog(tester);

    await tester.tap(find.widgetWithText(TextButton, 'Batal'));
    await tester.pumpAndSettle();

    expect(find.byType(AlertDialog), findsNothing);
    expect(authRepo.userAktif?.punyaPassword, isFalse);
  });
}
