import 'package:flutter_test/flutter_test.dart';
import 'package:upnvj_suruh/core/api/galat_api.dart';
import 'package:upnvj_suruh/data/fake/fake_auth_repository.dart';
import 'package:upnvj_suruh/data/fake/seed_data.dart';
import 'package:upnvj_suruh/domain/enums.dart';
import 'package:upnvj_suruh/domain/models/app_user.dart';

/// Tes aturan pemberian peran dan alur daftar-verifikasi-masuk (lihat kontrak
/// `AuthRepository`), lewat repository tiruan yang meniru perilaku server.
///
/// Yang dijaga: tidak ada jalan dari mendaftar sendiri menuju peran runner, dan
/// akun baru tidak bisa dipakai sebelum admin menyetujui KTM-nya.
void main() {
  const passwordUji = 'sandiAman123';
  const fotoUji = [1, 2, 3];

  Future<void> daftar(
    FakeAuthRepository repo, {
    String nama = 'Sari Utami',
    String nim = '2210511001',
    String noHp = '081200000001',
  }) => repo.daftar(
    nama: nama,
    nim: nim,
    noHp: noHp,
    password: passwordUji,
    namaBerkasKtm: 'ktm.jpg',
    fotoKtm: fotoUji,
  );

  /// Mendaftar, disetujui admin, lalu masuk dengan NIM. Mengembalikan akun yang
  /// sungguhan tersimpan, bukan yang digemakan kembali oleh pendaftaran.
  Future<AppUser> daftarDisetujuiLaluMasuk(
    FakeAuthRepository repo, {
    String nim = '2210511001',
  }) async {
    await daftar(repo, nim: nim);
    repo.setujuiPendaftaran(nim);
    return repo.masuk(identitas: nim, password: passwordUji);
  }

  late FakeAuthRepository repo;

  setUp(() {
    repo = FakeAuthRepository.belumMasuk();
    addTearDown(repo.dispose);
  });

  group('pemberian peran', () {
    test(
      'akun yang mendaftar sendiri selalu lahir sebagai klien saja',
      () async {
        final user = await daftarDisetujuiLaluMasuk(repo);

        expect(user.roles, {UserRole.klien});
        expect(user.isRunner, isFalse);
        expect(user.isAdmin, isFalse);
      },
    );

    test('akun baru tidak punya permukaan runner untuk ditukar', () async {
      final user = await daftarDisetujuiLaluMasuk(repo);

      expect(user.peranMobile, {UserRole.klien});
      expect(user.bisaGantiMode, isFalse);
      expect(user.peranBawaan, UserRole.klien);
    });
  });

  group('verifikasi admin', () {
    test('pendaftaran tidak membuat sesi dan memberi batas 1x24 jam', () async {
      final sebelum = DateTime.now();

      final hasil = await repo.daftar(
        nama: 'Sari Utami',
        nim: '2210511001',
        noHp: '081200000001',
        password: passwordUji,
        namaBerkasKtm: 'ktm.jpg',
        fotoKtm: fotoUji,
      );

      expect(repo.userAktif, isNull);
      expect(hasil.pesan, contains('1x24 jam'));
      expect(
        hasil.batasVerifikasi.difference(sebelum).inHours,
        inInclusiveRange(23, 24),
      );
    });

    test('belum bisa masuk selama masih menunggu verifikasi', () async {
      await daftar(repo);

      await expectLater(
        repo.masuk(identitas: '2210511001', password: passwordUji),
        throwsA(
          isA<GalatDilarang>().having(
            (g) => g.pesan,
            'pesan',
            contains('diperiksa admin'),
          ),
        ),
      );
      expect(repo.userAktif, isNull);
    });

    test('masuk dengan NIM sesudah disetujui, NIM ikut terbaca', () async {
      final user = await daftarDisetujuiLaluMasuk(repo);

      expect(user.nim, '2210511001');
      expect(user.noHp, '081200000001');
      expect(repo.userAktif, user);
    });

    test('ditolak admin: alasannya terbaca saat mencoba masuk', () async {
      await daftar(repo);
      repo.tolakPendaftaran('2210511001', 'Foto KTM buram');

      await expectLater(
        repo.masuk(identitas: '2210511001', password: passwordUji),
        throwsA(
          isA<GalatDilarang>().having(
            (g) => g.pesan,
            'pesan',
            contains('Foto KTM buram'),
          ),
        ),
      );
    });

    test('yang ditolak boleh mendaftar ulang dengan NIM yang sama', () async {
      await daftar(repo);
      repo.tolakPendaftaran('2210511001', 'Foto KTM buram');

      await daftar(repo, nama: 'Sari Utami Putri');
      repo.setujuiPendaftaran('2210511001');
      final user = await repo.masuk(
        identitas: '2210511001',
        password: passwordUji,
      );

      expect(user.nama, 'Sari Utami Putri');
    });

    test('status tidak bocor ke yang salah password', () async {
      await daftar(repo);

      await expectLater(
        repo.masuk(identitas: '2210511001', password: 'bukanIni123'),
        throwsA(isA<GalatTidakBerwenang>()),
      );
    });
  });

  group('bentrok saat mendaftar', () {
    test('NIM yang masih menunggu ditolak', () async {
      await daftar(repo);

      await expectLater(
        daftar(repo, noHp: '081200000002'),
        throwsA(
          isA<GalatBentrok>().having(
            (g) => g.pesan,
            'pesan',
            contains('sedang diperiksa'),
          ),
        ),
      );
    });

    test('NIM yang sudah disetujui ditolak', () async {
      await daftarDisetujuiLaluMasuk(repo);

      await expectLater(
        daftar(repo, noHp: '081200000002'),
        throwsA(isA<GalatBentrok>()),
      );
    });

    test('nomor HP milik akun lain ditolak', () async {
      await expectLater(
        daftar(repo, noHp: SeedData.klien.noHp),
        throwsA(isA<GalatBentrok>()),
      );
    });

    test('foto yang gagal pemeriksaan otomatis ditolak', () async {
      repo.alasanKtmDitolak = 'Foto ini tidak terbaca sebagai KTM UPNVJ.';

      await expectLater(daftar(repo), throwsA(isA<GalatPermintaan>()));
      // Tidak ada akun yang tercipta.
      repo.alasanKtmDitolak = null;
      await expectLater(daftar(repo), completes);
    });
  });

  group('masuk', () {
    test('akun lama tanpa NIM masuk dengan nomor HP', () async {
      final user = await repo.masuk(
        identitas: SeedData.runner.noHp,
        password: FakeAuthRepository.passwordContoh,
      );

      expect(user.id, SeedData.runner.id);
      expect(user.roles, SeedData.runner.roles);
    });

    test(
      'identitas tak dikenal dan password salah gagal sama persis',
      () async {
        Future<String> pesanGagal(String identitas, String password) async {
          try {
            await repo.masuk(identitas: identitas, password: password);
          } on GalatTidakBerwenang catch (galat) {
            return galat.pesan;
          }
          fail('seharusnya gagal');
        }

        final tidakAda = await pesanGagal('2299999999', passwordUji);
        final salah = await pesanGagal(SeedData.klien.noHp, 'bukanIni123');

        expect(tidakAda, salah);
      },
    );
  });
}
