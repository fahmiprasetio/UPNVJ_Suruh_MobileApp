import 'package:flutter/foundation.dart';

import '../models/app_user.dart';

/// Hasil pendaftaran yang berhasil masuk antrean verifikasi admin.
@immutable
class HasilPendaftaran {
  const HasilPendaftaran({required this.pesan, required this.batasVerifikasi});

  /// Kalimat dari server, siap ditampilkan apa adanya.
  final String pesan;

  /// Paling lambat kapan admin memutuskan (1x24 jam sejak mendaftar).
  final DateTime batasVerifikasi;
}

/// Kontrak autentikasi.
///
/// Mahasiswa mendaftar dengan nama, NIM, nomor HP, password, dan foto KTM. Foto
/// diperiksa otomatis di server (harus KTM UPNVJ dengan NIM yang sama), lalu
/// diverifikasi admin lewat dashboard web paling lambat 1x24 jam. Sesudah disetujui,
/// mahasiswa masuk dengan NIM + password. Akun admin dan akun lama tanpa NIM masuk
/// dengan nomor HP + password. Tidak ada kode OTP di mana pun.
///
/// ## Aturan pemberian peran
///
/// Satu aturan yang tidak boleh dilanggar implementasi mana pun:
///
/// **Pendaftaran mandiri selalu menghasilkan `{UserRole.klien}` saja. Peran runner
/// dan admin hanya boleh diberikan admin lewat dashboard web, tidak pernah lewat
/// aplikasi ini, dan tidak pernah atas permintaan sendiri.**
///
/// Alasannya bukan kerapian, melainkan siapa runner itu: runner adalah orang yang
/// dipercaya masuk ke kos orang dan memegang uang belanja, dan baru diangkat sesudah
/// wawancara. Kalau pendaftaran bisa menentukan perannya sendiri, seluruh pemeriksaan
/// peran di aplikasi ini kehilangan artinya.
///
/// Kontrak ini menegakkannya lewat bentuk, bukan lewat imbauan:
///
///   - [daftar] tidak punya parameter peran, jadi pemanggil tidak punya cara
///     menyebutkan peran yang ia inginkan.
///   - Tidak ada satu pun method di sini yang mengubah [AppUser.roles].
abstract interface class AuthRepository {
  Stream<AppUser?> watchUserAktif();

  AppUser? get userAktif;

  /// Mendaftarkan akun baru dengan NIM dan foto KTM. Selalu lahir sebagai klien.
  ///
  /// Tidak memasukkan penggunanya: akun baru menunggu verifikasi admin. Galat yang
  /// mungkin, masing-masing dengan kalimat yang layak ditampilkan:
  ///
  ///   - foto bukan KTM UPNVJ atau NIM-nya tidak cocok (`GalatPermintaan`),
  ///   - NIM sudah terdaftar / masih menunggu, atau nomor HP dipakai akun lain
  ///     (`GalatBentrok`),
  ///   - pemeriksa KTM di server sedang tidak tersedia (`GalatServer`).
  Future<HasilPendaftaran> daftar({
    required String nama,
    required String nim,
    required String noHp,
    required String password,
    required String namaBerkasKtm,
    required List<int> fotoKtm,
  });

  /// Masuk dengan NIM (atau nomor HP untuk akun tanpa NIM) dan password.
  ///
  /// Identitas yang tidak terdaftar dan password yang salah gagal dengan cara yang
  /// sama persis. Akun yang masih diverifikasi, ditolak admin, atau ditangguhkan
  /// gagal dengan `GalatDilarang` berisi penjelasannya, tapi hanya kalau passwordnya
  /// benar, supaya statusnya tidak bisa diintip orang lain.
  Future<AppUser> masuk({required String identitas, required String password});

  /// Mengatur atau mengganti password sendiri.
  ///
  /// [passwordLama] wajib untuk akun yang sudah punya password: sesi yang dicuri
  /// sesaat berlaku cuma sampai kedaluwarsa, sedangkan password yang diganti lewatnya
  /// bertahan jauh lebih lama.
  Future<AppUser> aturPassword({
    String? passwordLama,
    required String password,
  });

  /// Menyunting profil sendiri: nama, dan alamat bawaan.
  ///
  /// Tidak ada peran di sini (lihat aturan di atas) dan tidak ada nomor HP: nomor
  /// HP diganti lewat [gantiNomorHp] yang menuntut password.
  ///
  /// [alamat] boleh null atau kosong, artinya "tidak ada alamat tersimpan".
  Future<AppUser> perbaruiProfil({required String nama, String? alamat});

  /// Mengganti nomor HP sendiri, dibuktikan dengan password akun.
  ///
  /// Sesi yang sedang berjalan tidak berakhir. Yang berubah cuma [AppUser.noHp].
  Future<AppUser> gantiNomorHp({
    required String noHpBaru,
    required String password,
  });

  /// Alasan akun yang sedang masuk belum boleh dihapus, satu kalimat per alasan,
  /// atau daftar kosong kalau boleh.
  ///
  /// Dipanggil SEBELUM meminta password, supaya orang yang akunnya masih punya
  /// pesanan berjalan tahu itu lebih dulu. Kalimatnya sudah ditulis server untuk
  /// dibaca pemiliknya apa adanya.
  Future<List<String>> penghalangPenghapusanAkun();

  /// Menghapus akun sendiri, dibuktikan dengan password.
  ///
  /// Kalau berhasil, sesi ikut berakhir seperti [keluar]. Kalau server menolak
  /// karena masih ada penghalang atau passwordnya salah, sesi TIDAK berubah dan
  /// pemanggil menerima galat dengan kalimat yang layak ditampilkan.
  Future<void> hapusAkun({required String password});

  Future<void> keluar();
}
