import 'dart:async';
import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intl/date_symbol_data_local.dart';
import 'package:upnvj_suruh/app.dart';
import 'package:upnvj_suruh/core/config/batas_masukan.dart';
import 'package:upnvj_suruh/data/fake/fake_auth_repository.dart';
import 'package:upnvj_suruh/data/fake/fake_order_repository.dart';
import 'package:upnvj_suruh/data/fake/seed_data.dart';
import 'package:upnvj_suruh/core/providers/repository_providers.dart';
import 'package:upnvj_suruh/features/auth/pemilih_foto_ktm.dart';
import '../support/tiruan.dart';

/// Alur masuk diuji lewat aplikasi utuh, bukan layarnya sendirian, karena yang
/// paling mungkin salah bukan isi layarnya melainkan sambungannya: apakah
/// pengguna yang belum masuk benar-benar diantar ke sini, dan apakah ia benar-benar
/// pergi dari sini begitu sesinya ada.
/// PNG 1x1 yang sah, supaya pratinjau foto bisa didekode.
final fotoUji = base64Decode(
  'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==',
);

void main() {
  const passwordUji = 'sandiAman123';
  const nimUji = '2210511001';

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

  Future<FakeAuthRepository> bukaBelumMasuk(
    WidgetTester tester, {
    FakeAuthRepository? authRepository,
  }) async {
    final authRepo = authRepository ?? FakeAuthRepository.belumMasuk();
    addTearDown(authRepo.dispose);
    final orderRepo = FakeOrderRepository();
    addTearDown(orderRepo.dispose);

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          sumberTiruan,
          authRepositoryProvider.overrideWith((ref) => authRepo),
          orderRepositoryProvider.overrideWith((ref) => orderRepo),
          pemilihFotoKtmProvider.overrideWithValue(
            (sumber) async => FotoKtm(nama: 'ktm.png', isi: fotoUji),
          ),
        ],
        child: const UpnvjSuruhApp(),
      ),
    );
    await tester.pumpAndSettle();
    return authRepo;
  }

  Future<void> isi(WidgetTester tester, String label, String nilai) async {
    await tester.enterText(find.widgetWithText(TextFormField, label), nilai);
    await tester.pump();
  }

  /// Menekan tombol lewat tulisannya.
  ///
  /// Sengaja bukan `widgetWithText(ButtonStyleButton, ...)`: `byType` mencocokkan
  /// tipe persis, sementara `ButtonStyleButton` abstrak, jadi `FilledButton` tidak
  /// pernah cocok dan finder-nya diam-diam kosong.
  Future<void> tekan(WidgetTester tester, String label) async {
    await tester.tap(find.text(label));
    await tester.pumpAndSettle();
  }

  Future<void> masukLewatLayar(
    WidgetTester tester,
    String identitas, {
    String password = FakeAuthRepository.passwordContoh,
  }) async {
    await isi(tester, 'NIM atau Nomor HP', identitas);
    await isi(tester, 'Password', password);
    await tekan(tester, 'Masuk');
  }

  Future<void> isiFormDaftar(
    WidgetTester tester, {
    String nama = 'Sari Utami',
    String nim = nimUji,
    String noHp = '081200000001',
    bool pilihFoto = true,
  }) async {
    await tekan(tester, 'Daftar dengan KTM');
    await isi(tester, 'Nama Lengkap', nama);
    await isi(tester, 'NIM', nim);
    await isi(tester, 'Nomor HP / WhatsApp', noHp);
    await isi(tester, 'Buat Password', passwordUji);
    await isi(tester, 'Ulangi Password', passwordUji);
    if (pilihFoto) await tekan(tester, 'Galeri');
  }

  testWidgets('layar masuk memperkenalkan aplikasinya, bukan cuma memintanya', (
    tester,
  ) async {
    await bukaBelumMasuk(tester);

    // Ini layar pertama yang dilihat orang baru. Lencana, nama, dan satu kalimat
    // tentang apa yang dikerjakan aplikasi ini adalah alasan yang paling murah untuk
    // mempercayainya.
    expect(find.byType(Image), findsOneWidget);
    expect(find.text('UPNVJ Suruh'), findsOneWidget);
    expect(
      find.text('Apa pun yang kamu suruh, kami usahakan.'),
      findsOneWidget,
    );
  });

  testWidgets('kolom nama tidak memajang penghitung hurufnya', (tester) async {
    await bukaBelumMasuk(tester);
    await tekan(tester, 'Daftar dengan KTM');

    // Batasnya tetap ditegakkan validator, cuma angkanya yang tidak dipajang.
    expect(find.text('0/${BatasMasukan.nama}'), findsNothing);
  });

  testWidgets('yang belum masuk diantar ke layar masuk NIM + password', (
    tester,
  ) async {
    await bukaBelumMasuk(tester);

    expect(find.text('UPNVJ Suruh'), findsOneWidget);
    expect(
      find.widgetWithText(TextFormField, 'NIM atau Nomor HP'),
      findsOneWidget,
    );
    expect(find.widgetWithText(TextFormField, 'Password'), findsOneWidget);
    expect(find.text('Masuk'), findsOneWidget);
  });

  testWidgets('tidak ada kode OTP di layar masuk maupun daftar', (
    tester,
  ) async {
    await bukaBelumMasuk(tester);
    expect(find.textContaining('OTP'), findsNothing);
    expect(find.textContaining('kode'), findsNothing);

    await tekan(tester, 'Daftar dengan KTM');
    expect(find.textContaining('OTP'), findsOneWidget);
    // Satu-satunya penyebutan OTP di layar daftar adalah penegasan bahwa tidak ada.
    expect(find.text('Untuk dihubungi runner, tanpa kode OTP'), findsOneWidget);
  });

  testWidgets(
    'identitas yang bentuknya salah ditolak sebelum menyentuh server',
    (tester) async {
      final repo = await bukaBelumMasuk(tester);

      await masukLewatLayar(tester, '12345');

      expect(find.textContaining('NIM harus 10 angka'), findsOneWidget);
      expect(repo.userAktif, isNull);
    },
  );

  testWidgets('identitas kosong ditolak', (tester) async {
    await bukaBelumMasuk(tester);

    await tekan(tester, 'Masuk');

    expect(find.text('NIM atau nomor HP belum diisi'), findsOneWidget);
    expect(find.text('Password belum diisi'), findsOneWidget);
  });

  testWidgets(
    'nomor HP + password yang benar memasukkan pengguna dan layar masuk '
    'ditinggalkan',
    (tester) async {
      final repo = await bukaBelumMasuk(tester);

      await masukLewatLayar(tester, SeedData.klien.noHp);

      // Yang memindahkan layar adalah berubahnya sesi, bukan layar yang mendorong
      // dirinya sendiri.
      expect(
        find.widgetWithText(TextFormField, 'NIM atau Nomor HP'),
        findsNothing,
      );
      expect(repo.userAktif?.id, SeedData.klien.id);
    },
  );

  testWidgets(
    'password yang salah menampilkan galat dan tetap di layar masuk',
    (tester) async {
      final repo = await bukaBelumMasuk(tester);

      await masukLewatLayar(
        tester,
        SeedData.klien.noHp,
        password: 'salahTotal99',
      );

      expect(find.text('NIM/nomor HP atau password salah'), findsOneWidget);
      expect(find.text('Masuk'), findsOneWidget);
      expect(repo.userAktif, isNull);
    },
  );

  testWidgets('akun yang masih diverifikasi admin diberi tahu kenapa ditolak', (
    tester,
  ) async {
    final repo = await bukaBelumMasuk(tester);
    await tester.runAsync(
      () => repo.daftar(
        nama: 'Sari Utami',
        nim: nimUji,
        noHp: '081200000001',
        password: passwordUji,
        namaBerkasKtm: 'ktm.png',
        fotoKtm: fotoUji,
      ),
    );

    await masukLewatLayar(tester, nimUji, password: passwordUji);

    expect(find.textContaining('diperiksa admin'), findsOneWidget);
    expect(repo.userAktif, isNull);
  });

  group('daftar', () {
    testWidgets(
      'mendaftar dengan KTM, menunggu admin 1x24 jam, lalu masuk dengan NIM',
      (tester) async {
        final repo = await bukaBelumMasuk(tester);

        await isiFormDaftar(tester);
        expect(find.bySemanticsLabel('Pratinjau foto KTM'), findsOneWidget);
        await tekan(tester, 'Kirim Pendaftaran');

        expect(find.text('Pendaftaran Terkirim'), findsOneWidget);
        expect(find.textContaining('1x24 jam'), findsWidgets);
        // Belum masuk: akunnya masih menunggu admin.
        expect(repo.userAktif, isNull);

        repo.setujuiPendaftaran(nimUji);
        await tekan(tester, 'Kembali ke Halaman Masuk');

        // NIM-nya sudah terisi, tinggal password.
        final kolom = tester.widget<TextFormField>(
          find.widgetWithText(TextFormField, 'NIM atau Nomor HP'),
        );
        expect(kolom.controller!.text, nimUji);
        await isi(tester, 'Password', passwordUji);
        await tekan(tester, 'Masuk');

        expect(repo.userAktif?.nim, nimUji);
        expect(repo.userAktif?.nama, 'Sari Utami');
        expect(repo.userAktif?.isRunner, isFalse);
        expect(repo.userAktif?.isAdmin, isFalse);
      },
    );

    testWidgets('tanpa foto KTM ditolak sebelum dikirim', (tester) async {
      final repo = await bukaBelumMasuk(tester);

      await isiFormDaftar(tester, pilihFoto: false);
      await tekan(tester, 'Kirim Pendaftaran');

      expect(find.text('Foto KTM belum dipilih'), findsOneWidget);
      expect(find.text('Pendaftaran Terkirim'), findsNothing);
      expect(repo.userAktif, isNull);
    });

    testWidgets('NIM yang bentuknya salah ditolak', (tester) async {
      await bukaBelumMasuk(tester);

      await isiFormDaftar(tester, nim: '12345');
      await tekan(tester, 'Kirim Pendaftaran');

      expect(find.textContaining('NIM harus 10 angka'), findsOneWidget);
      expect(find.text('Pendaftaran Terkirim'), findsNothing);
    });

    testWidgets('foto yang bukan KTM menampilkan alasan penolakannya', (
      tester,
    ) async {
      final repo = await bukaBelumMasuk(tester);
      repo.alasanKtmDitolak = 'Foto ini tidak terbaca sebagai KTM UPNVJ.';

      await isiFormDaftar(tester);
      await tekan(tester, 'Kirim Pendaftaran');

      expect(
        find.text('Foto ini tidak terbaca sebagai KTM UPNVJ.'),
        findsOneWidget,
      );
      expect(find.text('Kirim Pendaftaran'), findsOneWidget);
    });

    testWidgets('nomor HP milik akun lain ditolak dengan kalimat server', (
      tester,
    ) async {
      await bukaBelumMasuk(tester);

      await isiFormDaftar(tester, noHp: SeedData.klien.noHp);
      await tekan(tester, 'Kirim Pendaftaran');

      expect(find.textContaining('sudah dipakai akun lain'), findsOneWidget);
    });

    testWidgets('nama kosong ditolak', (tester) async {
      await bukaBelumMasuk(tester);

      await isiFormDaftar(tester, nama: '');
      await tekan(tester, 'Kirim Pendaftaran');

      expect(find.text('Nama lengkap belum diisi'), findsOneWidget);
    });

    testWidgets('sudah punya akun mengembalikan ke langkah masuk', (
      tester,
    ) async {
      await bukaBelumMasuk(tester);

      await tekan(tester, 'Daftar dengan KTM');
      await tekan(tester, 'Masuk di sini');

      expect(find.text('Masuk'), findsOneWidget);
      expect(find.widgetWithText(TextFormField, 'Nama Lengkap'), findsNothing);
    });
  });

  testWidgets('keluar mengembalikan pengguna ke layar masuk', (tester) async {
    // Sisi lain dari pengalihan yang sama. Tanpa router yang menyimak sesi, layar
    // dalam tetap terbuka setelah pengguna keluar.
    final authRepo = FakeAuthRepository();
    addTearDown(authRepo.dispose);
    final orderRepo = FakeOrderRepository();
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
    expect(
      find.widgetWithText(TextFormField, 'NIM atau Nomor HP'),
      findsNothing,
    );

    // Tidak di-await di sini. Timer di dalamnya baru berjalan saat pengujinya
    // memompa frame, jadi menunggunya lebih dulu akan menggantung selamanya.
    unawaited(authRepo.keluar());
    // Jamnya dimajukan sendiri. `pumpAndSettle` berhenti begitu tidak ada frame
    // terjadwal, dan layar yang diam tidak menjadwalkan apa pun, jadi jeda di
    // dalam `keluar` tidak akan pernah lewat kalau cuma mengandalkan itu.
    await tester.pump(const Duration(milliseconds: 400));
    await tester.pumpAndSettle();

    expect(
      find.widgetWithText(TextFormField, 'NIM atau Nomor HP'),
      findsOneWidget,
    );
  });

  /// Kalimat yang menjelaskan kenapa orangnya tiba-tiba ada di layar masuk.
  ///
  /// Sesi yang berakhir sendiri tanpa keterangan terbaca sebagai aplikasi yang rusak,
  /// dan orang yang mengira aplikasinya rusak tidak mencoba masuk lagi. Yang dijaga di
  /// sini dua-duanya: kalimatnya muncul saat memang sesinya ditolak, dan TIDAK muncul
  /// untuk orang yang menekan keluar sendiri — kesalahan yang sama merugikannya, cuma
  /// ke arah sebaliknya.
  testWidgets('menjelaskan sesi yang berakhir sendiri', (tester) async {
    final authRepo = FakeAuthRepository.belumMasuk();
    addTearDown(authRepo.dispose);
    final orderRepo = FakeOrderRepository();
    addTearDown(orderRepo.dispose);

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          sumberTiruan,
          authRepositoryProvider.overrideWith((ref) => authRepo),
          orderRepositoryProvider.overrideWith((ref) => orderRepo),
          sesiDitolakProvider.overrideWith(SesiDitolakYangSudahMenyala.new),
        ],
        child: const UpnvjSuruhApp(),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.textContaining('Sesimu telah berakhir'), findsOneWidget);
  });

  testWidgets(
    'tidak menuduh sesi berakhir sendiri saat orangnya keluar sendiri',
    (tester) async {
      await bukaBelumMasuk(tester);

      expect(find.textContaining('Sesimu telah berakhir'), findsNothing);
    },
  );
}

/// Keadaan "sesi terakhir ditolak server", dipasang tes tanpa perlu server yang
/// sungguh menolak apa pun. Rangkaian dari 401 sampai ke keadaan ini diuji terpisah
/// di `test/providers/sesi_ditolak_test.dart`.
class SesiDitolakYangSudahMenyala extends SesiDitolak {
  @override
  bool build() => true;
}
