import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api/tindakan_terkelola.dart';
import '../../core/config/batas_masukan.dart';
import '../../core/format/validasi_kontak.dart';
import '../../core/theme/app_theme.dart';
import '../../domain/models/app_user.dart';
import '../../core/providers/repository_providers.dart';

/// Mengatur atau mengganti password sendiri, dalam satu langkah.
///
/// Akun yang sudah punya password harus memasukkan password lamanya: sesi yang
/// sedang berjalan saja tidak cukup untuk mengubah sesuatu yang bertahan lebih
/// lama dari sesi itu sendiri. Akun lama yang belum pernah punya password cukup
/// mengisi password baru.
///
/// Mengembalikan [AppUser] yang baru kalau berhasil, atau `null` kalau dibatalkan.
class AturPasswordDialog extends ConsumerStatefulWidget {
  const AturPasswordDialog({super.key, required this.sudahPunyaPassword});

  final bool sudahPunyaPassword;

  @override
  ConsumerState<AturPasswordDialog> createState() => _AturPasswordDialogState();
}

class _AturPasswordDialogState extends ConsumerState<AturPasswordDialog>
    with TindakanTerkelola<AturPasswordDialog> {
  final _formKey = GlobalKey<FormState>();
  final _passwordLamaController = TextEditingController();
  final _passwordController = TextEditingController();
  final _konfirmasiController = TextEditingController();

  @override
  void dispose() {
    _passwordLamaController.dispose();
    _passwordController.dispose();
    _konfirmasiController.dispose();
    super.dispose();
  }

  Future<void> _simpan() => jalankan(_formKey, () async {
    final user = await ref
        .read(authRepositoryProvider)
        .aturPassword(
          passwordLama: widget.sudahPunyaPassword
              ? _passwordLamaController.text
              : null,
          password: _passwordController.text,
        );
    if (mounted) Navigator.of(context).pop(user);
  });

  @override
  Widget build(BuildContext context) {
    return AlertDialog(
      title: Text(
        widget.sudahPunyaPassword ? 'Ganti password' : 'Atur password',
      ),
      content: Form(
        key: _formKey,
        child: SingleChildScrollView(
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(
                widget.sudahPunyaPassword
                    ? 'Masukkan password yang sedang kamu pakai, lalu password '
                          'barumu.'
                    : 'Buat password untuk masuk dengan NIM atau nomor HP-mu.',
              ),
              const SizedBox(height: AppTheme.spasiSedang),
              if (widget.sudahPunyaPassword) ...[
                TextFormField(
                  controller: _passwordLamaController,
                  obscureText: true,
                  autofocus: true,
                  enabled: !sedangMengirim,
                  maxLength: BatasMasukan.password,
                  decoration: const InputDecoration(
                    labelText: 'Password lama',
                    counterText: '',
                  ),
                  validator: (nilai) => (nilai ?? '').isEmpty
                      ? 'Password lama belum diisi'
                      : null,
                ),
                const SizedBox(height: AppTheme.spasiSedang),
              ],
              TextFormField(
                controller: _passwordController,
                obscureText: true,
                autofocus: !widget.sudahPunyaPassword,
                enabled: !sedangMengirim,
                maxLength: BatasMasukan.password,
                decoration: const InputDecoration(
                  labelText: 'Password baru',
                  counterText: '',
                ),
                validator: validasiPasswordBaru,
              ),
              const SizedBox(height: AppTheme.spasiSedang),
              TextFormField(
                controller: _konfirmasiController,
                obscureText: true,
                enabled: !sedangMengirim,
                maxLength: BatasMasukan.password,
                decoration: const InputDecoration(
                  labelText: 'Ulangi password baru',
                  counterText: '',
                ),
                validator: (nilai) => nilai != _passwordController.text
                    ? 'Password belum sama'
                    : null,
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
