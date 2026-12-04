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

/// Mengganti nomor HP sendiri: nomor baru + password akun, tanpa kode OTP.
///
/// Diuji lewat aplikasi utuh dari layar profil, bukan `GantiNomorHpDialog`
/// sendirian, karena yang paling mungkin salah bukan isi dialognya melainkan
/// sambungannya ke `authRepositoryProvider` yang sama dengan yang menonton
/// `userAktifProvider` -- kalau sambungan itu putus, nomor yang tampil di
/// kartu identitas tidak pernah ikut berubah walau dialognya sendiri melapor
/// berhasil.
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

  Future<FakeAuthRepository> bukaDialog(WidgetTester tester) async {
    final authRepo = FakeAuthRepository(userAwal: SeedData.klien);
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
    await tester.tap(find.widgetWithText(TextButton, 'Ganti nomor HP'));
    await tester.pumpAndSettle();

    return authRepo;
  }

  const nomorBaru = '081399998888';

  /// Dicari di dalam dialog saja: layar profil di belakangnya punya tombol
  /// "Simpan" sendiri untuk kartu sunting.
  Finder diDialog(Finder finder) =>
      find.descendant(of: find.byType(AlertDialog), matching: finder);
  Finder tombolSimpan() =>
      diDialog(find.widgetWithText(FilledButton, 'Simpan'));

  Future<void> isiDanSimpan(
    WidgetTester tester, {
    required String nomor,
    String password = FakeAuthRepository.passwordContoh,
  }) async {
    await tester.enterText(
      find.widgetWithText(TextFormField, 'Nomor HP baru'),
      nomor,
    );
    await tester.enterText(
      diDialog(find.widgetWithText(TextFormField, 'Password')),
      password,
    );
    await tester.tap(tombolSimpan());
    await tester.pump();
    await tester.pump(const Duration(milliseconds: 400));
    await tester.pumpAndSettle();
  }

  testWidgets('alur lengkap sampai nomornya berubah di kartu identitas', (
    tester,
  ) async {
    final authRepo = await bukaDialog(tester);
    expect(find.textContaining('kode'), findsNothing);

    await isiDanSimpan(tester, nomor: nomorBaru);

    // Dialognya tertutup, dan authRepositoryProvider sudah membawa nomor baru
    // -- yang membuktikan sambungannya, bukan cuma dialog yang melapor sendiri.
    expect(find.byType(AlertDialog), findsNothing);
    expect(authRepo.userAktif?.noHp, nomorBaru);

    final kartu = find.byKey(const ValueKey('kartu-identitas'));
    expect(
      find.descendant(of: kartu, matching: find.text(nomorBaru)),
      findsOneWidget,
    );
  });

  testWidgets('password yang salah menampilkan galat, dialog tidak tertutup', (
    tester,
  ) async {
    final authRepo = await bukaDialog(tester);

    await isiDanSimpan(tester, nomor: nomorBaru, password: 'bukanIni123');

    expect(find.byType(AlertDialog), findsOneWidget);
    expect(find.textContaining('Password salah'), findsOneWidget);
    // Dan nomor akunnya tidak ikut berubah gara-gara percobaan yang gagal.
    expect(authRepo.userAktif?.noHp, SeedData.klien.noHp);
  });

  testWidgets('nomor yang sama dengan sekarang ditolak sebelum ke server', (
    tester,
  ) async {
    await bukaDialog(tester);

    await tester.enterText(
      find.widgetWithText(TextFormField, 'Nomor HP baru'),
      SeedData.klien.noHp,
    );
    await tester.tap(tombolSimpan());
    await tester.pump();

    // Ditolak validator lokal: tidak ada jeda jaringan yang harus ditunggu.
    expect(find.textContaining('nomor yang sekarang'), findsOneWidget);
  });

  testWidgets('password kosong ditolak sebelum ke server', (tester) async {
    await bukaDialog(tester);

    await tester.enterText(
      find.widgetWithText(TextFormField, 'Nomor HP baru'),
      nomorBaru,
    );
    await tester.tap(tombolSimpan());
    await tester.pump();

    expect(find.text('Password belum diisi'), findsOneWidget);
  });

  testWidgets('nomor yang sudah dipakai akun lain ditolak', (tester) async {
    final authRepo = await bukaDialog(tester);

    await isiDanSimpan(tester, nomor: SeedData.runner.noHp);

    expect(find.textContaining('sudah dipakai akun lain'), findsOneWidget);
    expect(authRepo.userAktif?.noHp, SeedData.klien.noHp);
  });

  testWidgets('batal tidak mengubah apa pun', (tester) async {
    final authRepo = await bukaDialog(tester);

    await tester.tap(find.widgetWithText(TextButton, 'Batal'));
    await tester.pumpAndSettle();

    expect(find.byType(AlertDialog), findsNothing);
    expect(authRepo.userAktif?.noHp, SeedData.klien.noHp);
  });
}
