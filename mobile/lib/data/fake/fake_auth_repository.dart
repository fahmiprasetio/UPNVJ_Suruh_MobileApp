import 'dart:async';

import '../../core/api/galat_api.dart';
import '../../domain/enums.dart';
import '../../domain/models/app_user.dart';
import '../../domain/repositories/auth_repository.dart';
import 'seed_data.dart';

/// Status verifikasi pendaftar di tiruan ini, kembaran `StatusVerifikasi` di server.
enum _Status { menunggu, disetujui, ditolak }

/// Autentikasi palsu: mencocokkan NIM/nomor HP dan password ke daftar user contoh.
///
/// Bawaannya sudah "masuk" sebagai klien, supaya menjalankan aplikasi saat
/// mengembangkan layar tidak dimulai dengan mengetik NIM dan password setiap kali.
/// Itu kemudahan, bukan keharusan: layar masuknya sudah ada, dan
/// [FakeAuthRepository.belumMasuk] memulai dari sana.
///
/// Akun contoh di [SeedData] masuk dengan nomor HP-nya dan [passwordContoh].
class FakeAuthRepository implements AuthRepository {
  FakeAuthRepository({AppUser? userAwal})
    : _userAktif = userAwal ?? SeedData.klien;

  /// Mulai dalam keadaan belum masuk, sehingga aplikasi terbuka di layar masuk.
  FakeAuthRepository.belumMasuk() : _userAktif = null;

  /// Password semua akun contoh di [SeedData].
  static const String passwordContoh = 'rahasia123';

  static const Duration _jedaJaringan = Duration(milliseconds: 300);

  /// Satu kalimat untuk identitas tak dikenal maupun password salah, sama dengan
  /// server, supaya tebakan yang meleset tidak memberi tahu bahwa setengah
  /// jawabannya sudah benar.
  static const String _salahMasuk = 'NIM/nomor HP atau password salah';

  AppUser? _userAktif;

  /// Daftar akun yang dikenal, disalin supaya [daftar] tidak mengubah
  /// [SeedData.semuaUser] yang const dan dipakai bersama tes lain.
  final List<AppUser> _users = List.of(SeedData.semuaUser);

  /// Password per id akun. Tiruan ini menyimpannya apa adanya karena cuma dipakai
  /// pengembangan lokal; server sungguhan menyimpan hash-nya.
  late final Map<String, String> _password = {
    for (final u in SeedData.semuaUser) u.id: passwordContoh,
  };

  /// Status verifikasi per id akun. Akun yang tidak ada di sini dianggap
  /// disetujui, sama seperti akun lama di server.
  final Map<String, _Status> _status = {};
  final Map<String, String> _alasanPenolakan = {};

  /// Kalau diisi, foto KTM berikutnya dianggap gagal pemeriksaan otomatis dengan
  /// alasan ini. Untuk tes dan pengembang yang mau melihat layar penolakan.
  String? alasanKtmDitolak;

  /// Alasan penghapusan akun ditolak, diisi tes atau pengembang untuk melihat layar
  /// dalam keadaan "belum bisa dihapus". Kosong berarti boleh.
  ///
  /// Tiruan ini tidak punya pesanan sungguhan untuk diperiksa seperti server, jadi
  /// keadaannya diatur dari luar, bukan dihitung.
  List<String> penghalangPenghapusan = [];

  final StreamController<AppUser?> _controller =
      StreamController<AppUser?>.broadcast();

  @override
  AppUser? get userAktif => _userAktif;

  @override
  Stream<AppUser?> watchUserAktif() {
    late StreamController<AppUser?> kendali;
    StreamSubscription<AppUser?>? langganan;

    kendali = StreamController<AppUser?>(
      onListen: () {
        kendali.add(_userAktif);
        langganan = _controller.stream.listen(
          (user) {
            if (!kendali.isClosed) kendali.add(user);
          },
          onError: (Object e, StackTrace s) {
            if (!kendali.isClosed) kendali.addError(e, s);
          },
        );
      },
      onCancel: () => langganan?.cancel(),
    );

    return kendali.stream;
  }

  @override
  Future<HasilPendaftaran> daftar({
    required String nama,
    required String nim,
    required String noHp,
    required String password,
    required String namaBerkasKtm,
    required List<int> fotoKtm,
  }) async {
    await Future<void>.delayed(_jedaJaringan);

    final bersihNama = nama.trim();
    final bersihNim = nim.trim();
    final bersihNoHp = noHp.trim();
    if (bersihNama.isEmpty) throw const GalatPermintaan('Nama belum diisi.');
    if (fotoKtm.isEmpty) {
      throw const GalatPermintaan('Pilih ulang foto KTM-mu.');
    }

    final lama = _users.where((u) => u.nim == bersihNim).firstOrNull;
    final statusLama = lama == null ? null : _statusDari(lama);
    if (statusLama == _Status.menunggu) {
      throw const GalatBentrok(
        'Pendaftaran dengan NIM ini sudah masuk dan sedang diperiksa admin '
        '(maks 1x24 jam).',
      );
    }
    if (statusLama == _Status.disetujui) {
      throw const GalatBentrok(
        'NIM ini sudah terdaftar. Silakan masuk dengan NIM dan password-mu.',
      );
    }
    if (_users.any((u) => u.noHp == bersihNoHp && u.id != lama?.id)) {
      throw const GalatBentrok(
        'Nomor HP ini sudah dipakai akun lain. Gunakan nomor HP lain yang aktif.',
      );
    }

    final alasanKtm = alasanKtmDitolak;
    if (alasanKtm != null) throw GalatPermintaan(alasanKtm);

    // Yang pernah ditolak boleh mendaftar ulang dengan NIM yang sama; akunnya
    // ditimpa, bukan dibuat kedua kalinya.
    final user = AppUser(
      id: lama?.id ?? 'u-${DateTime.now().microsecondsSinceEpoch}',
      nama: bersihNama,
      noHp: bersihNoHp,
      nim: bersihNim,
      // Ditulis di sini, tidak pernah diterima dari pemanggil. Lihat aturan
      // pemberian peran di kontrak.
      roles: const {UserRole.klien},
      punyaPassword: true,
    );
    _users
      ..removeWhere((u) => u.id == user.id)
      ..add(user);
    _password[user.id] = password;
    _status[user.id] = _Status.menunggu;
    _alasanPenolakan.remove(user.id);

    return HasilPendaftaran(
      pesan:
          'Pendaftaran terkirim. Admin akan memverifikasi KTM-mu paling lambat '
          '1x24 jam.',
      batasVerifikasi: DateTime.now().add(const Duration(hours: 24)),
    );
  }

  /// Menyetujui pendaftar, seperti admin lewat dashboard web.
  void setujuiPendaftaran(String nim) {
    final user = _users.firstWhere((u) => u.nim == nim);
    _status[user.id] = _Status.disetujui;
  }

  /// Menolak pendaftar dengan alasan, seperti admin lewat dashboard web.
  void tolakPendaftaran(String nim, String alasan) {
    final user = _users.firstWhere((u) => u.nim == nim);
    _status[user.id] = _Status.ditolak;
    _alasanPenolakan[user.id] = alasan;
  }

  @override
  Future<AppUser> masuk({
    required String identitas,
    required String password,
  }) async {
    await Future<void>.delayed(_jedaJaringan);

    final bersih = identitas.trim();
    final user = _cariMenurutIdentitas(bersih);
    if (user == null || _password[user.id] != password) {
      throw const GalatTidakBerwenang(_salahMasuk);
    }

    // Status baru diungkap sesudah password terbukti benar, sama seperti server.
    switch (_statusDari(user)) {
      case _Status.menunggu:
        throw const GalatDilarang(
          'KTM-mu sedang diperiksa admin, paling lambat 1x24 jam sejak '
          'mendaftar. Coba masuk lagi setelah disetujui.',
        );
      case _Status.ditolak:
        final alasan = _alasanPenolakan[user.id];
        throw GalatDilarang(
          'Pendaftaranmu ditolak admin. '
          '${alasan == null ? '' : 'Alasannya: $alasan. '}'
          'Daftar ulang dengan NIM yang sama dan foto KTM yang benar.',
        );
      case _Status.disetujui:
        break;
    }

    final hasil = user.punyaPassword
        ? user
        : user.copyWith(punyaPassword: true);
    _ganti(hasil);
    _userAktif = hasil;
    _controller.add(hasil);
    return hasil;
  }

  @override
  Future<AppUser> aturPassword({
    String? passwordLama,
    required String password,
  }) async {
    await Future<void>.delayed(_jedaJaringan);

    final sekarang = _userAktif;
    if (sekarang == null) throw StateError('Belum masuk');

    final tersimpan = _password[sekarang.id];
    if (sekarang.punyaPassword && tersimpan != passwordLama) {
      throw const GalatPermintaan(
        'Password lama salah. Masukkan password yang sedang kamu pakai.',
      );
    }

    _password[sekarang.id] = password;
    final baru = sekarang.copyWith(punyaPassword: true);
    _ganti(baru);
    _userAktif = baru;
    _controller.add(baru);
    return baru;
  }

  @override
  Future<AppUser> perbaruiProfil({required String nama, String? alamat}) async {
    await Future<void>.delayed(_jedaJaringan);

    final sekarang = _userAktif;
    if (sekarang == null) {
      throw StateError('Belum masuk');
    }

    final bersihNama = nama.trim();
    if (bersihNama.isEmpty) {
      throw StateError('Nama tidak boleh kosong');
    }

    final bersihAlamat = alamat?.trim();

    // Dirakit lewat konstruktor, bukan `copyWith`. `copyWith` memperlakukan null
    // sebagai "jangan diubah", jadi lewat sana alamat tidak akan pernah bisa
    // dikosongkan lagi sesudah sekali diisi.
    final baru = AppUser(
      id: sekarang.id,
      nama: bersihNama,
      noHp: sekarang.noHp,
      nim: sekarang.nim,
      roles: sekarang.roles,
      punyaPassword: sekarang.punyaPassword,
      alamat: bersihAlamat == null || bersihAlamat.isEmpty
          ? null
          : bersihAlamat,
    );

    _ganti(baru);
    _userAktif = baru;
    _controller.add(baru);
    return baru;
  }

  @override
  Future<AppUser> gantiNomorHp({
    required String noHpBaru,
    required String password,
  }) async {
    await Future<void>.delayed(_jedaJaringan);

    final sekarang = _userAktif;
    if (sekarang == null) throw StateError('Belum masuk');

    if (_password[sekarang.id] != password) {
      throw const GalatPermintaan(
        'Password salah. Masukkan password akunmu untuk mengganti nomor HP.',
      );
    }

    final bersih = noHpBaru.trim();
    if (bersih == sekarang.noHp) {
      throw const GalatPermintaan(
        'Ini nomor yang sama dengan sekarang, tidak ada yang perlu diganti.',
      );
    }
    if (_users.any((u) => u.noHp == bersih && u.id != sekarang.id)) {
      throw const GalatPermintaan(
        'Nomor ini sudah dipakai akun lain. Pastikan nomornya benar, atau '
        'hubungi admin kalau menurutmu ini keliru.',
      );
    }

    final baru = sekarang.copyWith(noHp: bersih);
    _ganti(baru);
    _userAktif = baru;
    _controller.add(baru);
    return baru;
  }

  @override
  Future<List<String>> penghalangPenghapusanAkun() async {
    await Future<void>.delayed(_jedaJaringan);

    if (_userAktif == null) {
      throw StateError('Belum masuk');
    }

    return List.unmodifiable(penghalangPenghapusan);
  }

  @override
  Future<void> hapusAkun({required String password}) async {
    await Future<void>.delayed(_jedaJaringan);

    final sekarang = _userAktif;
    if (sekarang == null) {
      throw StateError('Belum masuk');
    }

    if (_password[sekarang.id] != password) {
      throw const GalatPermintaan(
        'Password salah. Periksa lagi password-mu lalu coba lagi.',
      );
    }

    if (penghalangPenghapusan.isNotEmpty) {
      throw GalatBentrok(penghalangPenghapusan.join('\n'));
    }

    _users.removeWhere((u) => u.id == sekarang.id);
    _password.remove(sekarang.id);
    _status.remove(sekarang.id);
    _userAktif = null;
    _controller.add(null);
  }

  @override
  Future<void> keluar() async {
    await Future<void>.delayed(_jedaJaringan);
    _userAktif = null;
    _controller.add(null);
  }

  /// Memakai satu akun contoh langsung, tanpa password.
  ///
  /// Hanya untuk alat penguji ganti akun. Sengaja bukan [masuk], karena [masuk]
  /// adalah alur sungguhan yang bentuknya harus tetap sama dengan server; alat
  /// penguji yang menumpang di alur itu akan pelan-pelan membengkokkannya.
  void pakaiAkunUji(AppUser user) {
    _userAktif = user;
    _controller.add(user);
  }

  AppUser? _cariMenurutIdentitas(String identitas) {
    // Aturan yang sama dengan server: diawali 0 berarti nomor HP, selain itu NIM.
    if (identitas.isEmpty) return null;
    return identitas.startsWith('0')
        ? _users.where((u) => u.noHp == identitas).firstOrNull
        : _users.where((u) => u.nim == identitas).firstOrNull;
  }

  _Status _statusDari(AppUser user) => _status[user.id] ?? _Status.disetujui;

  /// Ikut memperbarui daftar akun contoh, supaya keluar lalu masuk lagi tidak
  /// mengembalikan data lamanya.
  void _ganti(AppUser baru) {
    final indeks = _users.indexWhere((u) => u.id == baru.id);
    if (indeks >= 0) _users[indeks] = baru;
  }

  void dispose() => _controller.close();
}
