import '../config/batas_masukan.dart';

/// Validator kolom nomor HP.
///
/// Pola yang sama dengan yang dipakai server (`[NomorHp]` di backend). Kalau
/// berbeda, akan ada nomor yang lolos di sini lalu ditolak di sana, dan pengguna
/// melihat penolakan tanpa tahu bagian mana yang salah.
///
/// Nomor HP kini cuma kontak, bukan bukti identitas: tidak ada kode OTP yang
/// dikirim ke sana. Tetap divalidasi karena runner dan admin memakainya untuk
/// menghubungi pemilik akun.
String? validasiNoHp(String? nilai) {
  final bersih = (nilai ?? '').trim();
  if (bersih.isEmpty) return 'Nomor HP belum diisi';
  if (!RegExp(r'^08\d{8,13}$').hasMatch(bersih)) {
    return 'Nomor HP diawali 08 dan berisi 10 sampai 15 angka';
  }
  return null;
}

/// Validator kolom NIM: 10 angka, tidak diawali 0, sama dengan `[Nim]` di backend.
///
/// Tidak boleh diawali 0 bukan aturan kampus, tapi cara server membedakan NIM dari
/// nomor HP di kolom masuk yang sama: yang diawali 0 dianggap nomor HP.
String? validasiNim(String? nilai) {
  final bersih = (nilai ?? '').trim();
  if (bersih.isEmpty) return 'NIM belum diisi';
  if (!RegExp('^[1-9]\\d{${BatasMasukan.nim - 1}}\$').hasMatch(bersih)) {
    return 'NIM harus ${BatasMasukan.nim} angka, sesuai yang tertera di KTM';
  }
  return null;
}

/// Validator kolom masuk "NIM atau nomor HP".
///
/// Diawali 0 berarti nomor HP (akun admin dan akun lama tanpa NIM), selain itu NIM.
/// Aturan yang sama dengan `PemeriksaPassword.AdalahNomorHp` di backend.
String? validasiIdentitas(String? nilai) {
  final bersih = (nilai ?? '').trim();
  if (bersih.isEmpty) return 'NIM atau nomor HP belum diisi';
  return bersih.startsWith('0') ? validasiNoHp(bersih) : validasiNim(bersih);
}

/// Validator password baru: wajib diisi dan memenuhi panjang minimal server.
String? validasiPasswordBaru(String? nilai) {
  final isi = nilai ?? '';
  if (isi.isEmpty) return 'Password belum diisi';
  if (isi.length < BatasMasukan.passwordMinimal) {
    return 'Minimal ${BatasMasukan.passwordMinimal} karakter';
  }
  return null;
}
