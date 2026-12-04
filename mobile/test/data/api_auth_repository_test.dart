import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:upnvj_suruh/core/api/galat_api.dart';
import 'package:upnvj_suruh/core/api/klien_api.dart';
import 'package:upnvj_suruh/data/api/api_auth_repository.dart';
import 'package:upnvj_suruh/data/api/sesi_token.dart';
import 'package:upnvj_suruh/domain/enums.dart';

/// Bentuk jawaban yang ditiru di sini disalin dari `UserResponse` dan
/// `MasukResponse` di API. Kalau kontraknya berubah di sana, yang benar adalah
/// memperbarui tes ini bersamaan, bukan melonggarkan pembacaannya supaya lolos.
void main() {
  const passwordUji = 'sandiAman123';
  const fotoUji = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a];
  const jawabanUser = {
    'id': '11111111-1111-1111-1111-111111111111',
    'nama': 'Dina Rahmawati',
    'noHp': '081234567890',
    'alamat': 'Kos Melati',
    'roles': ['Klien'],
  };

  /// [badanMentah] dipakai untuk jawaban yang memang bukan JSON objek. Menirunya
  /// sebagai `{}` akan menguji hal yang berbeda dari yang benar-benar dikirim server.
  ({ApiAuthRepository repo, SesiToken sesi, List<http.Request> dikirim}) buat(
    Map<String, Object?> Function(http.Request permintaan) jawab, {
    int status = 200,
    String? badanMentah,
  }) {
    final dikirim = <http.Request>[];
    final sesi = SesiToken();

    final klien = KlienApi(
      baseUrl: 'http://uji.local',
      token: () => sesi.nilai,
      klien: MockClient((permintaan) async {
        dikirim.add(permintaan);
        return http.Response(
          badanMentah ?? jsonEncode(jawab(permintaan)),
          status,
          headers: {'content-type': 'application/json; charset=utf-8'},
        );
      }),
    );

    final repo = ApiAuthRepository(klien: klien, sesi: sesi);
    addTearDown(repo.dispose);
    return (repo: repo, sesi: sesi, dikirim: dikirim);
  }

  group('perbaruiProfil', () {
    test('mengirim PUT dengan nama yang sudah dirapikan', () async {
      final uji = buat((_) => jawabanUser);

      await uji.repo.perbaruiProfil(
        nama: '  Dina Rahmawati ',
        alamat: ' Kos Melati ',
      );

      expect(uji.dikirim.single.method, 'PUT');
      expect(uji.dikirim.single.url.path, '/api/auth/saya');
      expect(jsonDecode(uji.dikirim.single.body), {
        'nama': 'Dina Rahmawati',
        'alamat': 'Kos Melati',
      });
    });

    /// Yang paling penting dijaga di sini. Peran dan nomor HP tidak boleh ikut
    /// berangkat, bukan karena server akan mengabaikannya, tapi karena kode yang
    /// mengirim sesuatu yang tidak boleh diberikan akan dibaca orang berikutnya
    /// sebagai sesuatu yang seharusnya bisa.
    test('tidak pernah mengirim peran maupun nomor HP', () async {
      final uji = buat((_) => jawabanUser);

      await uji.repo.perbaruiProfil(nama: 'Dina', alamat: null);

      final badan = jsonDecode(uji.dikirim.single.body) as Map<String, dynamic>;
      expect(badan.containsKey('roles'), isFalse);
      expect(badan.containsKey('noHp'), isFalse);
    });

    test('alamat kosong dikirim sebagai null, bukan string kosong', () async {
      final uji = buat((_) => jawabanUser);

      await uji.repo.perbaruiProfil(nama: 'Dina', alamat: '   ');

      expect(
        (jsonDecode(uji.dikirim.single.body) as Map<String, dynamic>)['alamat'],
        isNull,
      );
    });

    /// Server yang memutuskan bentuk akhirnya: ia memangkas spasi dan menyimpan
    /// alamat kosong sebagai null. Merakit user dari apa yang barusan dikirim
    /// berarti layar menampilkan sesuatu yang berbeda dari yang tersimpan.
    test(
      'user aktif diambil dari jawaban server, bukan dari yang dikirim',
      () async {
        final uji = buat((_) => {...jawabanUser, 'nama': 'Nama Dari Server'});

        final hasil = await uji.repo.perbaruiProfil(nama: 'Nama Dikirim');

        expect(hasil.nama, 'Nama Dari Server');
        expect(uji.repo.userAktif?.nama, 'Nama Dari Server');
      },
    );

    test('perubahan disiarkan ke penyimak user aktif', () async {
      final uji = buat((_) => {...jawabanUser, 'nama': 'Nama Baru'});
      final terlihat = <String?>[];
      final langganan = uji.repo.watchUserAktif().listen(
        (user) => terlihat.add(user?.nama),
      );
      addTearDown(langganan.cancel);

      await uji.repo.perbaruiProfil(nama: 'Nama Baru');
      await Future<void>.delayed(Duration.zero);

      expect(terlihat.last, 'Nama Baru');
    });
  });

  /// Badan multipart dibaca sebagai latin1: isinya memuat byte foto yang belum
  /// tentu UTF-8 yang sah.
  String badanMultipart(http.Request permintaan) =>
      latin1.decode(permintaan.bodyBytes);

  Future<void> daftarUji(ApiAuthRepository repo, {String nim = '2210511087'}) =>
      repo.daftar(
        nama: '  Dina Rahmawati ',
        nim: ' $nim ',
        noHp: ' 081234567890 ',
        password: passwordUji,
        namaBerkasKtm: 'ktm.png',
        fotoKtm: fotoUji,
      );

  Map<String, Object?> jawabanDaftar(http.Request _) => {
    'pesan': 'Pendaftaran terkirim. Admin akan memverifikasi KTM-mu.',
    'batasVerifikasiPada': '2026-12-04T10:00:00Z',
  };

  group('daftar', () {
    test(
      'mengirim multipart berisi data yang dirapikan dan foto KTM',
      () async {
        final uji = buat(jawabanDaftar, status: 201);

        await daftarUji(uji.repo);

        final permintaan = uji.dikirim.single;
        expect(permintaan.method, 'POST');
        expect(permintaan.url.path, '/api/auth/daftar');
        expect(
          permintaan.headers['content-type'],
          startsWith('multipart/form-data'),
        );
        final badan = badanMultipart(permintaan);
        expect(badan, contains('name="Nama"\r\n\r\nDina Rahmawati\r\n'));
        expect(badan, contains('name="Nim"\r\n\r\n2210511087\r\n'));
        expect(badan, contains('name="NoHp"\r\n\r\n081234567890\r\n'));
        expect(badan, contains('name="Password"\r\n\r\n$passwordUji\r\n'));
        expect(badan, contains('name="FotoKtm"; filename="ktm.png"'));
      },
    );

    test('mengembalikan pesan dan batas verifikasi dari server', () async {
      final uji = buat(jawabanDaftar, status: 201);

      final hasil = await uji.repo.daftar(
        nama: 'Dina',
        nim: '2210511087',
        noHp: '081234567890',
        password: passwordUji,
        namaBerkasKtm: 'ktm.jpg',
        fotoKtm: fotoUji,
      );

      expect(hasil.pesan, contains('Admin akan memverifikasi'));
      expect(hasil.batasVerifikasi.toUtc(), DateTime.utc(2026, 12, 4, 10));
    });

    test('tidak pernah mengirim peran apa pun', () async {
      final uji = buat(jawabanDaftar, status: 201);

      await daftarUji(uji.repo);

      final badan = badanMultipart(uji.dikirim.single).toLowerCase();
      expect(badan, isNot(contains('name="roles"')));
      expect(badan, isNot(contains('name="role"')));
    });

    test('mendaftar tidak membuat sesi: akun menunggu verifikasi', () async {
      final uji = buat(jawabanDaftar, status: 201);

      await daftarUji(uji.repo);

      expect(uji.sesi.adaSesi, isFalse);
      expect(uji.repo.userAktif, isNull);
    });

    test('foto yang bukan KTM muncul sebagai GalatPermintaan', () async {
      final uji = buat(
        (_) => {
          'title': 'Foto KTM tidak valid',
          'detail': 'Foto ini tidak terbaca sebagai KTM UPNVJ.',
        },
        status: 422,
      );

      await expectLater(
        daftarUji(uji.repo),
        throwsA(
          isA<GalatPermintaan>().having(
            (g) => g.pesan,
            'pesan',
            'Foto ini tidak terbaca sebagai KTM UPNVJ.',
          ),
        ),
      );
    });

    test('NIM yang sudah terdaftar muncul sebagai GalatBentrok', () async {
      final uji = buat(
        (_) => {
          'title': 'NIM ini sudah terdaftar',
          'detail': 'NIM ini sudah terdaftar. Silakan masuk.',
        },
        status: 409,
      );

      await expectLater(daftarUji(uji.repo), throwsA(isA<GalatBentrok>()));
    });
  });

  group('masuk', () {
    Map<String, Object?> jawabanMasuk({List<String> roles = const ['Klien']}) =>
        {
          'token': 'token-abc',
          'kedaluwarsaPada': '2026-08-28T12:00:00Z',
          'user': {...jawabanUser, 'nim': '2210511087', 'roles': roles},
        };

    test('mengirim identitas yang dirapikan dan password apa adanya', () async {
      final uji = buat((_) => jawabanMasuk());

      await uji.repo.masuk(
        identitas: ' 2210511087 ',
        password: ' $passwordUji',
      );

      expect(uji.dikirim.single.url.path, '/api/auth/masuk');
      expect(jsonDecode(uji.dikirim.single.body), {
        'identitas': '2210511087',
        'password': ' $passwordUji',
      });
    });

    test('menyimpan token lalu mengumumkan usernya beserta NIM', () async {
      final uji = buat((_) => jawabanMasuk());

      final user = await uji.repo.masuk(
        identitas: '2210511087',
        password: passwordUji,
      );

      expect(uji.sesi.nilai, 'token-abc');
      expect(uji.repo.userAktif, user);
      expect(user.nim, '2210511087');
    });

    test('permintaan sesudah masuk sudah membawa token', () async {
      // Urutannya penting: layar yang bangun karena user berubah langsung menembak
      // permintaan berikutnya, dan permintaan itu harus sudah bertoken.
      final uji = buat(
        (permintaan) => permintaan.url.path == '/api/auth/masuk'
            ? jawabanMasuk()
            : jawabanUser,
      );

      await uji.repo.masuk(identitas: '2210511087', password: passwordUji);
      await uji.repo.perbaruiProfil(nama: 'Dina');

      expect(uji.dikirim.last.headers['Authorization'], 'Bearer token-abc');
    });

    test('akun dua peran terbaca keduanya', () async {
      final uji = buat((_) => jawabanMasuk(roles: ['Klien', 'Runner']));

      final user = await uji.repo.masuk(
        identitas: '081234567893',
        password: passwordUji,
      );

      expect(user.roles, {UserRole.klien, UserRole.runner});
      expect(user.bisaGantiMode, isTrue);
    });

    test(
      'peran yang belum dikenal aplikasi diabaikan, bukan menggagalkan masuk',
      () async {
        // Server yang lebih baru bisa menambah peran. Aplikasi yang menolak masuk
        // gara-gara itu memaksa pengguna memperbarui sebelum bisa melakukan apa pun.
        final uji = buat((_) => jawabanMasuk(roles: ['Klien', 'Supervisor']));

        final user = await uji.repo.masuk(
          identitas: '2210511087',
          password: passwordUji,
        );

        expect(user.roles, {UserRole.klien});
      },
    );

    test(
      'password salah muncul sebagai GalatTidakBerwenang dan tidak membuat sesi',
      () async {
        final uji = buat(
          (_) => {'title': 'NIM/nomor HP atau password salah'},
          status: 401,
        );

        await expectLater(
          uji.repo.masuk(identitas: '2210511087', password: 'salah'),
          throwsA(isA<GalatTidakBerwenang>()),
        );
        expect(uji.sesi.adaSesi, isFalse);
        expect(uji.repo.userAktif, isNull);
      },
    );

    test('akun yang masih diverifikasi admin muncul sebagai GalatDilarang '
        'dengan kalimat server', () async {
      const kalimat =
          'KTM-mu sedang diperiksa admin, paling lambat 1x24 jam sejak '
          'mendaftar.';
      final uji = buat(
        (_) => {
          'title': 'Akunmu masih diverifikasi admin',
          'detail': kalimat,
          'statusVerifikasi': 'Menunggu',
        },
        status: 403,
      );

      await expectLater(
        uji.repo.masuk(identitas: '2210511087', password: passwordUji),
        throwsA(isA<GalatDilarang>().having((g) => g.pesan, 'pesan', kalimat)),
      );
      expect(uji.sesi.adaSesi, isFalse);
    });

    test(
      'jawaban tanpa token ditolak, bukan diterima sebagai sesi kosong',
      () async {
        final uji = buat((_) => {'user': jawabanUser});

        await expectLater(
          uji.repo.masuk(identitas: '2210511087', password: passwordUji),
          throwsStateError,
        );
        expect(uji.sesi.adaSesi, isFalse);
      },
    );

    test('perubahan user sampai ke pengamat', () async {
      final uji = buat((_) => jawabanMasuk());
      final terlihat = <String?>[];
      final langganan = uji.repo.watchUserAktif().listen(
        (u) => terlihat.add(u?.nama),
      );

      await uji.repo.masuk(identitas: '2210511087', password: passwordUji);
      await Future<void>.delayed(Duration.zero);

      expect(terlihat, [null, 'Dina Rahmawati']);
      await langganan.cancel();
    });
  });

  group('aturPassword', () {
    test('mengirim password lama dan baru', () async {
      final uji = buat((_) => {...jawabanUser, 'punyaPassword': true});

      final hasil = await uji.repo.aturPassword(
        passwordLama: 'lamaSekali1',
        password: passwordUji,
      );

      expect(uji.dikirim.single.url.path, '/api/auth/saya/password');
      expect(jsonDecode(uji.dikirim.single.body), {
        'passwordLama': 'lamaSekali1',
        'password': passwordUji,
      });
      expect(hasil.punyaPassword, isTrue);
      expect(uji.repo.userAktif?.punyaPassword, isTrue);
    });

    test('akun tanpa password tidak mengirim password lama', () async {
      final uji = buat((_) => {...jawabanUser, 'punyaPassword': true});

      await uji.repo.aturPassword(password: passwordUji);

      expect(jsonDecode(uji.dikirim.single.body), {'password': passwordUji});
    });

    test('password lama yang salah muncul sebagai GalatPermintaan', () async {
      final uji = buat(
        (_) => {
          'title': 'Password lama salah',
          'detail':
              'Password lama salah. Masukkan password yang sedang kamu pakai.',
        },
        status: 400,
      );

      await expectLater(
        uji.repo.aturPassword(passwordLama: 'keliru', password: passwordUji),
        throwsA(isA<GalatPermintaan>()),
      );
    });
  });

  group('gantiNomorHp', () {
    test('mengirim nomor baru yang dirapikan dan password', () async {
      final uji = buat((_) => {...jawabanUser, 'noHp': '081399998888'});

      final hasil = await uji.repo.gantiNomorHp(
        noHpBaru: ' 081399998888 ',
        password: passwordUji,
      );

      expect(uji.dikirim.single.url.path, '/api/auth/saya/nomor-hp');
      expect(jsonDecode(uji.dikirim.single.body), {
        'noHpBaru': '081399998888',
        'password': passwordUji,
      });
      expect(hasil.noHp, '081399998888');
      expect(uji.repo.userAktif?.noHp, '081399998888');
    });

    test('password salah muncul sebagai GalatPermintaan', () async {
      final uji = buat(
        (_) => {'title': 'Password salah', 'detail': 'Password salah.'},
        status: 400,
      );

      await expectLater(
        uji.repo.gantiNomorHp(noHpBaru: '081399998888', password: 'keliru'),
        throwsA(isA<GalatPermintaan>()),
      );
    });
  });

  group('keluar', () {
    test('membuang token dan user aktif', () async {
      final uji = buat(
        (_) => {
          'token': 'token-abc',
          'kedaluwarsaPada': '2026-08-28T12:00:00Z',
          'user': jawabanUser,
        },
      );
      await uji.repo.masuk(identitas: '081234567890', password: passwordUji);

      await uji.repo.keluar();

      expect(uji.sesi.adaSesi, isFalse);
      expect(uji.repo.userAktif, isNull);
    });

    test('permintaan sesudah keluar tidak lagi membawa token', () async {
      // Kalau tokennya dibuang belakangan, layar yang bereaksi pada user yang jadi
      // null sempat mengirim permintaan terakhir atas nama orang yang baru keluar.
      final uji = buat(
        (permintaan) => permintaan.url.path == '/api/auth/masuk'
            ? {
                'token': 'token-abc',
                'kedaluwarsaPada': '2026-08-28T12:00:00Z',
                'user': jawabanUser,
              }
            : jawabanUser,
      );
      await uji.repo.masuk(identitas: '081234567890', password: passwordUji);

      await uji.repo.keluar();
      await uji.repo.perbaruiProfil(nama: 'x');

      expect(uji.dikirim.last.headers.containsKey('Authorization'), isFalse);
    });
  });
}
