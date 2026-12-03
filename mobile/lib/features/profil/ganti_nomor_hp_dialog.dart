import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api/tindakan_terkelola.dart';
import '../../core/config/batas_masukan.dart';
import '../../core/format/validasi_kontak.dart';
import '../../core/theme/app_theme.dart';
import '../../domain/models/app_user.dart';
import '../../core/providers/repository_providers.dart';

/// Mengganti nomor HP: nomor baru + password akun, dalam satu langkah.
///
/// ## Kenapa dialog, bukan satu kolom di kartu sunting
///
/// Nama dan alamat di kartu sunting berubah lewat satu isian karena tidak ada
/// yang perlu dibuktikan selain "ini yang kamu mau". Nomor HP beda: runner dan
/// admin memakainya untuk menghubungi pemilik akun (dan akun tanpa NIM masuk
/// dengannya), jadi menggantinya menuntut password. Siapa pun yang sempat
/// memegang HP orang lain sebentar tidak boleh bisa memindahkan kontak akunnya.
///
/// Nomor HP tidak lagi diverifikasi lewat kode OTP; ia cuma kontak.
///
/// Mengembalikan [AppUser] yang baru kalau berhasil, atau `null` kalau dibatalkan.
class GantiNomorHpDialog extends ConsumerStatefulWidget {
  const GantiNomorHpDialog({super.key, required this.noHpSekarang});

  final String noHpSekarang;

  @override
  ConsumerState<GantiNomorHpDialog> createState() => _GantiNomorHpDialogState();
}

class _GantiNomorHpDialogState extends ConsumerState<GantiNomorHpDialog>
    with TindakanTerkelola<GantiNomorHpDialog> {
  final _formKey = GlobalKey<FormState>();
  final _noHpController = TextEditingController();
  final _passwordController = TextEditingController();

  @override
  void dispose() {
    _noHpController.dispose();
    _passwordController.dispose();
    super.dispose();
  }

  /// Sama dengan [validasiNoHp], ditambah satu pemeriksaan yang cuma berlaku
  /// di sini: nomor yang diketik tidak boleh sama dengan yang sedang dipakai
  /// sekarang, karena tidak ada yang perlu diganti kalau begitu.
  String? _validasiNoHp(String? nilai) {
    final galat = validasiNoHp(nilai);
    if (galat != null) return galat;
    if ((nilai ?? '').trim() == widget.noHpSekarang) {
      return 'Ini nomor yang sekarang, tidak ada yang perlu diganti';
    }
    return null;
  }

  Future<void> _simpan() => jalankan(_formKey, () async {
    final user = await ref
        .read(authRepositoryProvider)
        .gantiNomorHp(
          noHpBaru: _noHpController.text.trim(),
          password: _passwordController.text,
        );
    if (mounted) Navigator.of(context).pop(user);
  });

  @override
  Widget build(BuildContext context) {
    return AlertDialog(
      title: const Text('Ganti nomor HP'),
      content: Form(
        key: _formKey,
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            const Text(
              'Masukkan nomor HP baru dan password akunmu untuk memastikan '
              'ini benar kamu.',
            ),
            const SizedBox(height: AppTheme.spasiSedang),
            TextFormField(
              controller: _noHpController,
              keyboardType: TextInputType.phone,
              autofocus: true,
              enabled: !sedangMengirim,
              inputFormatters: [
                FilteringTextInputFormatter.digitsOnly,
                LengthLimitingTextInputFormatter(BatasMasukan.nomorHp),
              ],
              decoration: const InputDecoration(
                labelText: 'Nomor HP baru',
                hintText: '08xxxxxxxxxx',
              ),
              validator: _validasiNoHp,
            ),
            const SizedBox(height: AppTheme.spasiSedang),
            TextFormField(
              controller: _passwordController,
              obscureText: true,
              enabled: !sedangMengirim,
              maxLength: BatasMasukan.password,
              decoration: const InputDecoration(
                labelText: 'Password',
                counterText: '',
              ),
              validator: (nilai) =>
                  (nilai ?? '').isEmpty ? 'Password belum diisi' : null,
            ),
            if (galatTindakan != null) ...[
              const SizedBox(height: AppTheme.spasiSedang),
              Text(
                galatTindakan!,
                style: TextStyle(color: Theme.of(context).colorScheme.error),
              ),
            ],
          ],
        ),
      ),
      actions: [
        TextButton(
          onPressed: sedangMengirim ? null : () => Navigator.of(context).pop(),
          child: const Text('Batal'),
        ),
        FilledButton(
          onPressed: sedangMengirim ? null : _simpan,
          child: sedangMengirim
              ? const SizedBox(
                  height: 18,
                  width: 18,
                  child: CircularProgressIndicator(strokeWidth: 2),
                )
              : const Text('Simpan'),
        ),
      ],
    );
  }
}
