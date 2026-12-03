import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:image_picker/image_picker.dart';

/// Foto KTM yang sudah dipilih, siap ditampilkan dan dikirim.
@immutable
class FotoKtm {
  const FotoKtm({required this.nama, required this.isi});

  final String nama;
  final Uint8List isi;
}

/// Dari mana foto KTM diambil.
enum SumberFotoKtm { kamera, galeri }

/// Membuka kamera atau galeri dan mengembalikan foto yang dipilih, atau null kalau
/// pengguna membatalkan.
typedef PemilihFotoKtm = Future<FotoKtm?> Function(SumberFotoKtm sumber);

/// Pemilih foto KTM, lewat provider supaya tes bisa menggantinya tanpa kamera.
final pemilihFotoKtmProvider = Provider<PemilihFotoKtm>(
  (ref) => _pilihLewatImagePicker,
);

Future<FotoKtm?> _pilihLewatImagePicker(SumberFotoKtm sumber) async {
  final foto = await ImagePicker().pickImage(
    // Di web tidak ada kamera yang bisa dipanggil langsung; galeri = pemilih berkas.
    source: sumber == SumberFotoKtm.kamera && !kIsWeb
        ? ImageSource.camera
        : ImageSource.gallery,
    // Cukup tajam untuk dibaca OCR dan admin, tanpa menghabiskan kuota mahasiswa.
    // Tulisan KTM kecil, jadi lebih longgar dari foto bukti (1600).
    maxWidth: 2000,
    imageQuality: 90,
  );
  if (foto == null) return null;
  return FotoKtm(nama: foto.name, isi: await foto.readAsBytes());
}
