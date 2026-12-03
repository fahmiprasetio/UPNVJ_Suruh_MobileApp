import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../core/api/tindakan_terkelola.dart';
import '../../core/config/batas_masukan.dart';
import '../../core/format/formatters.dart';
import '../../core/format/validasi_kontak.dart';
import '../../core/providers/repository_providers.dart';
import '../../core/router/app_router.dart';
import '../../domain/repositories/auth_repository.dart';
import 'pemilih_foto_ktm.dart';

/// Langkah autentikasi yang sedang aktif.
enum _Langkah { masuk, daftar, terkirim }

/// Batas ukuran foto KTM, sama dengan `PenyimpanKtm.BatasUkuranByte` di backend.
const int _batasUkuranKtm = 8 * 1024 * 1024;

const Color _hijau = Color(0xFF00AA13);
const Color _hijauTua = Color(0xFF00880C);
const Color _tinta = Color(0xFF111827);
const Color _abu = Color(0xFF6B7280);
const Color _garis = Color(0xFFE5E7EB);

/// Layar masuk dan daftar UPNVJ Suruh.
///
/// Masuk: NIM (atau nomor HP untuk admin dan akun lama) + password, tanpa OTP.
///
/// Daftar: nama, NIM, nomor HP (kontak saja), password, dan foto KTM. Server
/// memeriksa foto itu otomatis; yang lolos masuk antrean verifikasi admin, dan
/// akunnya baru bisa dipakai masuk sesudah admin menyetujui (paling lambat 1x24 jam).
class MasukScreen extends ConsumerStatefulWidget {
  const MasukScreen({super.key});

  @override
  ConsumerState<MasukScreen> createState() => _MasukScreenState();
}

class _MasukScreenState extends ConsumerState<MasukScreen>
    with TindakanTerkelola<MasukScreen> {
  final _formKey = GlobalKey<FormState>();
  final _identitasController = TextEditingController();
  final _namaController = TextEditingController();
  final _nimController = TextEditingController();
  final _noHpController = TextEditingController();
  final _passwordController = TextEditingController();
  final _konfirmasiPasswordController = TextEditingController();

  _Langkah _langkah = _Langkah.masuk;
  bool _sembunyikanPassword = true;
  FotoKtm? _fotoKtm;
  bool _sedangMemilihFoto = false;
  HasilPendaftaran? _hasilDaftar;

  @override
  void dispose() {
    _identitasController.dispose();
    _namaController.dispose();
    _nimController.dispose();
    _noHpController.dispose();
    _passwordController.dispose();
    _konfirmasiPasswordController.dispose();
    super.dispose();
  }

  String? _validasiNama(String? nilai) {
    final bersih = (nilai ?? '').trim();
    if (bersih.isEmpty) return 'Nama lengkap belum diisi';
    if (bersih.length > BatasMasukan.nama) {
      return 'Nama maksimal ${BatasMasukan.nama} karakter';
    }
    return null;
  }

  Future<void> _masuk() => jalankan(_formKey, () async {
    FocusScope.of(context).unfocus();
    await ref
        .read(authRepositoryProvider)
        .masuk(
          identitas: _identitasController.text.trim(),
          password: _passwordController.text,
        );
    ref.read(sesiDitolakProvider.notifier).padamkan();
    ref.invalidate(userAktifProvider);
    if (mounted) context.go(Rute.beranda);
  });

  Future<void> _daftar() => jalankan(_formKey, () async {
    FocusScope.of(context).unfocus();
    // Sudah dijamin ada oleh validator kolom foto; form tidak lolos tanpanya.
    final foto = _fotoKtm!;
    final hasil = await ref
        .read(authRepositoryProvider)
        .daftar(
          nama: _namaController.text.trim(),
          nim: _nimController.text.trim(),
          noHp: _noHpController.text.trim(),
          password: _passwordController.text,
          namaBerkasKtm: foto.nama,
          fotoKtm: foto.isi,
        );
    if (!mounted) return;
    setState(() {
      _hasilDaftar = hasil;
      _langkah = _Langkah.terkirim;
    });
  });

  Future<void> _pilihFoto(SumberFotoKtm sumber) async {
    setState(() => _sedangMemilihFoto = true);
    try {
      final foto = await ref.read(pemilihFotoKtmProvider)(sumber);
      if (foto == null || !mounted) return;
      if (foto.isi.length > _batasUkuranKtm) {
        _kabari('Foto terlalu besar (maks 8 MB). Coba foto lain.');
        return;
      }
      setState(() => _fotoKtm = foto);
    } catch (_) {
      if (mounted) _kabari('Foto gagal dibuka. Coba foto lain.');
    } finally {
      if (mounted) setState(() => _sedangMemilihFoto = false);
    }
  }

  void _kabari(String pesan) {
    ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(pesan)));
  }

  void _keMasuk({String? identitas}) {
    _passwordController.clear();
    _konfirmasiPasswordController.clear();
    if (identitas != null) _identitasController.text = identitas;
    setState(() {
      _langkah = _Langkah.masuk;
      galatTindakan = null;
    });
  }

  void _keDaftar() {
    _passwordController.clear();
    setState(() {
      _langkah = _Langkah.daftar;
      galatTindakan = null;
    });
  }

  void _kirimDariKeyboard() {
    if (sedangMengirim) return;
    switch (_langkah) {
      case _Langkah.masuk:
        _masuk();
      case _Langkah.daftar:
        _daftar();
      case _Langkah.terkirim:
        break;
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      backgroundColor: const Color(0xFFF8F9FA),
      body: ListView(
        padding: EdgeInsets.zero,
        children: [
          const _PanelMerekAloha(),
          Padding(
            padding: const EdgeInsets.fromLTRB(20, 16, 20, 32),
            child: Center(
              child: ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: 440),
                child: Container(
                  padding: const EdgeInsets.all(24),
                  decoration: BoxDecoration(
                    color: Colors.white,
                    borderRadius: BorderRadius.circular(24),
                    border: Border.all(color: _garis),
                    boxShadow: [
                      BoxShadow(
                        color: Colors.black.withValues(alpha: 0.04),
                        blurRadius: 16,
                        offset: const Offset(0, 6),
                      ),
                    ],
                  ),
                  child: CallbackShortcuts(
                    bindings: {
                      const SingleActivator(LogicalKeyboardKey.enter):
                          _kirimDariKeyboard,
                      const SingleActivator(LogicalKeyboardKey.numpadEnter):
                          _kirimDariKeyboard,
                    },
                    child: Form(
                      key: _formKey,
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: [
                          if (ref.watch(sesiDitolakProvider)) ...[
                            const _KotakGalatAloha.pemberitahuan(
                              pesan:
                                  'Sesimu telah berakhir. Silakan masuk kembali, '
                                  'seluruh data dan riwayat pesananmu tetap aman.',
                            ),
                            const SizedBox(height: 16),
                          ],
                          if (ref
                              .watch(sesiTokenProvider)
                              .penyimpananBermasalah) ...[
                            const _KotakGalatAloha(
                              pesan:
                                  'Penyimpanan aman perangkat bermasalah. '
                                  'Jangan gunakan perangkat publik/bersama.',
                            ),
                            const SizedBox(height: 16),
                          ],
                          ...switch (_langkah) {
                            _Langkah.masuk => _isiMasuk(),
                            _Langkah.daftar => _isiDaftar(),
                            _Langkah.terkirim => _isiTerkirim(),
                          },
                          if (galatTindakan != null) ...[
                            const SizedBox(height: 16),
                            _KotakGalatAloha(pesan: galatTindakan!),
                          ],
                        ],
                      ),
                    ),
                  ),
                ),
              ),
            ),
          ),
        ],
      ),
    );
  }

  List<Widget> _isiMasuk() => [
    const _JudulLangkah(
      ikon: Icons.login_rounded,
      judul: 'Masuk ke Akun',
      keterangan: 'Masuk dengan NIM dan password-mu.',
    ),
    const SizedBox(height: 20),
    TextFormField(
      controller: _identitasController,
      autofocus: true,
      keyboardType: TextInputType.number,
      textInputAction: TextInputAction.next,
      onFieldSubmitted: (_) {
        if (_passwordController.text.isNotEmpty) {
          _kirimDariKeyboard();
        } else {
          FocusScope.of(context).nextFocus();
        }
      },
      inputFormatters: [
        FilteringTextInputFormatter.digitsOnly,
        LengthLimitingTextInputFormatter(BatasMasukan.nomorHp),
      ],
      style: _gayaIsian,
      decoration: _dekorasi(
        label: 'NIM atau Nomor HP',
        ikon: Icons.badge_outlined,
        petunjuk: 'Admin & akun lama tanpa NIM: pakai nomor HP',
      ),
      validator: validasiIdentitas,
    ),
    const SizedBox(height: 16),
    _kolomPassword(
      textInputAction: TextInputAction.done,
      onFieldSubmitted: (_) => _kirimDariKeyboard(),
      // Password lama yang lebih pendek dari aturan sekarang tetap harus bisa
      // dipakai masuk; yang menilai benar-salahnya server.
      validator: (nilai) =>
          (nilai ?? '').isEmpty ? 'Password belum diisi' : null,
    ),
    const SizedBox(height: 18),
    _tombolUtamaAloha(
      label: 'Masuk',
      ikon: Icons.arrow_forward_rounded,
      aksi: _masuk,
    ),
    const SizedBox(height: 16),
    _TautanGanti(
      tanya: 'Belum punya akun? ',
      label: 'Daftar dengan KTM',
      onTap: sedangMengirim ? null : _keDaftar,
    ),
  ];

  List<Widget> _isiDaftar() => [
    _JudulLangkah(
      ikon: Icons.arrow_back_rounded,
      judul: 'Daftar Akun Baru',
      keterangan: 'Khusus mahasiswa UPNVJ, dengan NIM dan foto KTM.',
      tombolKembali: true,
      onKembali: sedangMengirim ? null : _keMasuk,
    ),
    const SizedBox(height: 20),
    TextFormField(
      controller: _namaController,
      maxLength: BatasMasukan.nama,
      buildCounter: _tanpaPenghitung,
      textInputAction: TextInputAction.next,
      textCapitalization: TextCapitalization.words,
      style: _gayaIsian,
      decoration: _dekorasi(
        label: 'Nama Lengkap',
        ikon: Icons.person_outline_rounded,
        petunjuk: 'Sesuai yang tertera di KTM',
      ),
      validator: _validasiNama,
    ),
    const SizedBox(height: 16),
    TextFormField(
      controller: _nimController,
      keyboardType: TextInputType.number,
      textInputAction: TextInputAction.next,
      inputFormatters: [
        FilteringTextInputFormatter.digitsOnly,
        LengthLimitingTextInputFormatter(BatasMasukan.nim),
      ],
      style: _gayaIsian,
      decoration: _dekorasi(
        label: 'NIM',
        ikon: Icons.badge_outlined,
        petunjuk: '10 angka, dipakai untuk masuk',
      ),
      validator: validasiNim,
    ),
    const SizedBox(height: 16),
    TextFormField(
      controller: _noHpController,
      keyboardType: TextInputType.phone,
      textInputAction: TextInputAction.next,
      inputFormatters: [
        FilteringTextInputFormatter.digitsOnly,
        LengthLimitingTextInputFormatter(BatasMasukan.nomorHp),
      ],
      style: _gayaIsian,
      decoration: _dekorasi(
        label: 'Nomor HP / WhatsApp',
        ikon: Icons.phone_android_rounded,
        petunjuk: 'Untuk dihubungi runner, tanpa kode OTP',
      ),
      validator: validasiNoHp,
    ),
    const SizedBox(height: 16),
    _kolomPassword(
      label: 'Buat Password',
      textInputAction: TextInputAction.next,
      onFieldSubmitted: (_) => FocusScope.of(context).nextFocus(),
      validator: validasiPasswordBaru,
    ),
    const SizedBox(height: 16),
    TextFormField(
      controller: _konfirmasiPasswordController,
      obscureText: _sembunyikanPassword,
      textInputAction: TextInputAction.done,
      style: _gayaIsian,
      decoration: _dekorasiPassword('Ulangi Password'),
      validator: (nilai) {
        if (nilai == null || nilai.isEmpty) return 'Ulangi passwordmu';
        if (nilai != _passwordController.text) return 'Password belum sama';
        return null;
      },
    ),
    const SizedBox(height: 20),
    _KolomFotoKtm(
      foto: _fotoKtm,
      sibuk: _sedangMemilihFoto || sedangMengirim,
      onPilih: _pilihFoto,
    ),
    const SizedBox(height: 18),
    _tombolUtamaAloha(
      label: 'Kirim Pendaftaran',
      ikon: Icons.send_rounded,
      aksi: _daftar,
    ),
    const SizedBox(height: 16),
    _TautanGanti(
      tanya: 'Sudah punya akun? ',
      label: 'Masuk di sini',
      onTap: sedangMengirim ? null : _keMasuk,
    ),
  ];

  List<Widget> _isiTerkirim() {
    final hasil = _hasilDaftar!;
    return [
      Center(
        child: Container(
          width: 64,
          height: 64,
          decoration: const BoxDecoration(
            color: Color(0xFFE8F8EA),
            shape: BoxShape.circle,
          ),
          child: const Icon(
            Icons.mark_email_read_outlined,
            color: _hijau,
            size: 32,
          ),
        ),
      ),
      const SizedBox(height: 16),
      const Text(
        'Pendaftaran Terkirim',
        textAlign: TextAlign.center,
        style: TextStyle(
          fontSize: 18,
          fontWeight: FontWeight.w800,
          color: _tinta,
        ),
      ),
      const SizedBox(height: 8),
      Text(
        hasil.pesan,
        textAlign: TextAlign.center,
        style: const TextStyle(fontSize: 13.5, color: _abu, height: 1.4),
      ),
      const SizedBox(height: 16),
      Container(
        padding: const EdgeInsets.all(14),
        decoration: BoxDecoration(
          color: const Color(0xFFF9FAFB),
          borderRadius: BorderRadius.circular(14),
          border: Border.all(color: _garis),
        ),
        child: Row(
          children: [
            const Icon(Icons.schedule_rounded, color: _hijau, size: 20),
            const SizedBox(width: 10),
            Expanded(
              child: Text(
                'Diverifikasi paling lambat '
                '${formatTanggalJam(hasil.batasVerifikasi)}. Setelah '
                'disetujui, masuk dengan NIM ${_nimController.text.trim()} '
                'dan password yang kamu buat.',
                style: const TextStyle(
                  fontSize: 12.5,
                  color: Color(0xFF374151),
                  height: 1.4,
                ),
              ),
            ),
          ],
        ),
      ),
      const SizedBox(height: 20),
      _tombolUtamaAloha(
        label: 'Kembali ke Halaman Masuk',
        ikon: Icons.login_rounded,
        aksi: () async => _keMasuk(identitas: _nimController.text.trim()),
      ),
    ];
  }

  static const TextStyle _gayaIsian = TextStyle(
    fontSize: 14.5,
    fontWeight: FontWeight.w600,
    color: _tinta,
  );

  static Widget? _tanpaPenghitung(
    BuildContext context, {
    required int currentLength,
    required bool isFocused,
    required int? maxLength,
  }) => null;

  Widget _kolomPassword({
    String label = 'Password',
    TextInputAction textInputAction = TextInputAction.done,
    ValueChanged<String>? onFieldSubmitted,
    required FormFieldValidator<String> validator,
  }) => TextFormField(
    controller: _passwordController,
    obscureText: _sembunyikanPassword,
    maxLength: BatasMasukan.password,
    buildCounter: _tanpaPenghitung,
    textInputAction: textInputAction,
    onFieldSubmitted: onFieldSubmitted,
    style: _gayaIsian,
    decoration: _dekorasiPassword(label),
    validator: validator,
  );

  InputDecoration _dekorasiPassword(String label) => _dekorasi(
    label: label,
    ikon: Icons.lock_outline_rounded,
    akhiran: IconButton(
      tooltip: _sembunyikanPassword
          ? 'Tampilkan password'
          : 'Sembunyikan password',
      icon: Icon(
        _sembunyikanPassword
            ? Icons.visibility_outlined
            : Icons.visibility_off_outlined,
        color: _abu,
        size: 20,
      ),
      onPressed: () =>
          setState(() => _sembunyikanPassword = !_sembunyikanPassword),
    ),
  );

  static InputDecoration _dekorasi({
    required String label,
    required IconData ikon,
    String? petunjuk,
    Widget? akhiran,
  }) => InputDecoration(
    labelText: label,
    helperText: petunjuk,
    prefixIcon: Icon(ikon, color: _hijau, size: 20),
    suffixIcon: akhiran,
    filled: true,
    fillColor: const Color(0xFFF9FAFB),
    contentPadding: const EdgeInsets.symmetric(horizontal: 16, vertical: 14),
    border: OutlineInputBorder(
      borderRadius: BorderRadius.circular(14),
      borderSide: const BorderSide(color: _garis),
    ),
    enabledBorder: OutlineInputBorder(
      borderRadius: BorderRadius.circular(14),
      borderSide: const BorderSide(color: _garis),
    ),
    focusedBorder: OutlineInputBorder(
      borderRadius: BorderRadius.circular(14),
      borderSide: const BorderSide(color: _hijau, width: 1.8),
    ),
  );

  Widget _tombolUtamaAloha({
    required String label,
    required IconData ikon,
    required Future<void> Function() aksi,
  }) => SizedBox(
    height: 50,
    child: ElevatedButton(
      onPressed: sedangMengirim ? null : aksi,
      style: ElevatedButton.styleFrom(
        backgroundColor: _hijau,
        foregroundColor: Colors.white,
        disabledBackgroundColor: const Color(0xFF86EFAC),
        disabledForegroundColor: Colors.white,
        elevation: 0,
        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(14)),
      ),
      child: sedangMengirim
          ? const SizedBox(
              height: 20,
              width: 20,
              child: CircularProgressIndicator(
                strokeWidth: 2,
                color: Colors.white,
              ),
            )
          : Row(
              mainAxisAlignment: MainAxisAlignment.center,
              children: [
                Flexible(
                  child: Text(
                    label,
                    overflow: TextOverflow.ellipsis,
                    style: const TextStyle(
                      fontSize: 15,
                      fontWeight: FontWeight.w800,
                      letterSpacing: 0.2,
                    ),
                  ),
                ),
                const SizedBox(width: 8),
                Icon(ikon, size: 18),
              ],
            ),
    ),
  );
}

/// Judul tiap langkah, dengan ikon bulat di kiri. Kalau [onKembali] diisi,
/// ikonnya jadi tombol kembali.
class _JudulLangkah extends StatelessWidget {
  const _JudulLangkah({
    required this.ikon,
    required this.judul,
    required this.keterangan,
    this.tombolKembali = false,
    this.onKembali,
  });

  final IconData ikon;
  final String judul;
  final String keterangan;
  final bool tombolKembali;
  final VoidCallback? onKembali;

  @override
  Widget build(BuildContext context) {
    final bisaKembali = tombolKembali;
    final lingkaran = Container(
      width: 36,
      height: 36,
      decoration: BoxDecoration(
        color: bisaKembali ? const Color(0xFFF3F4F6) : const Color(0xFFE8F8EA),
        shape: BoxShape.circle,
      ),
      child: Icon(
        ikon,
        color: bisaKembali ? const Color(0xFF374151) : _hijau,
        size: bisaKembali ? 18 : 20,
      ),
    );

    return Row(
      children: [
        if (bisaKembali)
          Tooltip(
            message: 'Kembali',
            child: InkWell(
              onTap: onKembali,
              borderRadius: BorderRadius.circular(100),
              child: lingkaran,
            ),
          )
        else
          lingkaran,
        const SizedBox(width: 12),
        Expanded(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(
                judul,
                style: const TextStyle(
                  fontSize: 17,
                  fontWeight: FontWeight.w800,
                  color: _tinta,
                ),
              ),
              const SizedBox(height: 2),
              Text(
                keterangan,
                style: const TextStyle(fontSize: 12.5, color: _abu),
              ),
            ],
          ),
        ),
      ],
    );
  }
}

/// "Belum punya akun? Daftar" dan kebalikannya.
class _TautanGanti extends StatelessWidget {
  const _TautanGanti({
    required this.tanya,
    required this.label,
    required this.onTap,
  });

  final String tanya;
  final String label;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    return Wrap(
      alignment: WrapAlignment.center,
      crossAxisAlignment: WrapCrossAlignment.center,
      children: [
        Text(
          tanya,
          style: const TextStyle(fontSize: 13, color: Color(0xFF4B5563)),
        ),
        InkWell(
          onTap: onTap,
          borderRadius: BorderRadius.circular(6),
          child: Padding(
            padding: const EdgeInsets.symmetric(horizontal: 4, vertical: 2),
            child: Text(
              label,
              style: const TextStyle(
                fontSize: 13,
                fontWeight: FontWeight.w800,
                color: _hijauTua,
              ),
            ),
          ),
        ),
      ],
    );
  }
}

/// Kolom foto KTM: pratinjau, tombol kamera/galeri, dan galat kalau belum dipilih.
///
/// Berbentuk [FormField] supaya ikut divalidasi bersama kolom lain: form tidak
/// terkirim tanpa foto, dan pesannya muncul di tempat yang sama dengan galat kolom
/// lain, bukan di snackbar yang hilang sendiri.
class _KolomFotoKtm extends StatelessWidget {
  const _KolomFotoKtm({
    required this.foto,
    required this.sibuk,
    required this.onPilih,
  });

  final FotoKtm? foto;
  final bool sibuk;
  final ValueChanged<SumberFotoKtm> onPilih;

  @override
  Widget build(BuildContext context) {
    return FormField<FotoKtm>(
      validator: (_) => foto == null ? 'Foto KTM belum dipilih' : null,
      builder: (state) {
        final adaGalat = state.hasError && foto == null;
        return Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            const Text(
              'Foto KTM',
              style: TextStyle(
                fontSize: 14,
                fontWeight: FontWeight.w800,
                color: _tinta,
              ),
            ),
            const SizedBox(height: 4),
            const Text(
              'Foto seluruh kartu, tidak terpotong, dan NIM terbaca jelas. '
              'Foto diperiksa otomatis, lalu diverifikasi admin paling lambat '
              '1x24 jam. Hanya admin yang bisa melihatnya.',
              style: TextStyle(fontSize: 12, color: _abu, height: 1.4),
            ),
            const SizedBox(height: 10),
            Container(
              height: 170,
              decoration: BoxDecoration(
                color: const Color(0xFFF9FAFB),
                borderRadius: BorderRadius.circular(14),
                border: Border.all(
                  color: adaGalat ? const Color(0xFFDC2626) : _garis,
                  width: adaGalat ? 1.4 : 1,
                ),
              ),
              clipBehavior: Clip.antiAlias,
              child: foto == null
                  ? const Center(
                      child: Column(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          Icon(
                            Icons.badge_outlined,
                            size: 40,
                            color: Color(0xFF9CA3AF),
                          ),
                          SizedBox(height: 6),
                          Text(
                            'Belum ada foto KTM',
                            style: TextStyle(fontSize: 12.5, color: _abu),
                          ),
                        ],
                      ),
                    )
                  : Image.memory(
                      foto!.isi,
                      fit: BoxFit.contain,
                      semanticLabel: 'Pratinjau foto KTM',
                      errorBuilder: (context, error, stackTrace) =>
                          const Center(
                            child: Text(
                              'Pratinjau tidak bisa ditampilkan',
                              style: TextStyle(fontSize: 12.5, color: _abu),
                            ),
                          ),
                    ),
            ),
            if (adaGalat) ...[
              const SizedBox(height: 6),
              Text(
                state.errorText ?? '',
                style: const TextStyle(
                  color: Color(0xFFDC2626),
                  fontSize: 12,
                  fontWeight: FontWeight.w600,
                ),
              ),
            ],
            const SizedBox(height: 10),
            Row(
              children: [
                Expanded(
                  child: OutlinedButton.icon(
                    onPressed: sibuk
                        ? null
                        : () => onPilih(SumberFotoKtm.kamera),
                    icon: const Icon(Icons.photo_camera_outlined, size: 18),
                    label: Text(foto == null ? 'Kamera' : 'Foto ulang'),
                    style: _gayaTombolFoto,
                  ),
                ),
                const SizedBox(width: 10),
                Expanded(
                  child: OutlinedButton.icon(
                    onPressed: sibuk
                        ? null
                        : () => onPilih(SumberFotoKtm.galeri),
                    icon: const Icon(Icons.photo_library_outlined, size: 18),
                    label: Text(foto == null ? 'Galeri' : 'Ganti foto'),
                    style: _gayaTombolFoto,
                  ),
                ),
              ],
            ),
          ],
        );
      },
    );
  }

  static final ButtonStyle _gayaTombolFoto = OutlinedButton.styleFrom(
    foregroundColor: _hijauTua,
    side: const BorderSide(color: _hijau),
    shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(12)),
    minimumSize: const Size(0, 44),
  );
}

/// Hero Banner Atas Aloha Gojek dengan Warna Hijau Terang dan Maskot
class _PanelMerekAloha extends StatelessWidget {
  const _PanelMerekAloha();

  @override
  Widget build(BuildContext context) {
    return Container(
      width: double.infinity,
      decoration: const BoxDecoration(
        gradient: LinearGradient(
          begin: Alignment.topCenter,
          end: Alignment.bottomCenter,
          colors: [Color(0xFF00AA13), Color(0xFF007E0F)],
        ),
        borderRadius: BorderRadius.vertical(bottom: Radius.circular(32)),
      ),
      child: SafeArea(
        bottom: false,
        child: Padding(
          padding: const EdgeInsets.fromLTRB(24, 24, 24, 32),
          child: Column(
            children: [
              // Logo Lencana Maskot Buaya
              Container(
                height: 96,
                width: 96,
                padding: const EdgeInsets.all(8),
                decoration: BoxDecoration(
                  color: Colors.white,
                  shape: BoxShape.circle,
                  boxShadow: [
                    BoxShadow(
                      color: Colors.black.withValues(alpha: 0.12),
                      blurRadius: 16,
                      offset: const Offset(0, 4),
                    ),
                  ],
                ),
                child: Image.asset(
                  'assets/logo/lencana.png',
                  fit: BoxFit.contain,
                  cacheWidth: 256,
                ),
              ),
              const SizedBox(height: 16),
              const Text(
                'UPNVJ Suruh',
                style: TextStyle(
                  color: Colors.white,
                  fontSize: 22,
                  fontWeight: FontWeight.w900,
                  letterSpacing: -0.3,
                ),
              ),
              const SizedBox(height: 4),
              Text(
                'Apa pun yang kamu suruh, kami usahakan.',
                textAlign: TextAlign.center,
                style: TextStyle(
                  color: Colors.white.withValues(alpha: 0.9),
                  fontSize: 13,
                  fontWeight: FontWeight.w500,
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

/// Kotak Galat Bergaya Aloha Modern
class _KotakGalatAloha extends StatelessWidget {
  const _KotakGalatAloha({required this.pesan}) : _salahPengguna = true;

  const _KotakGalatAloha.pemberitahuan({required this.pesan})
    : _salahPengguna = false;

  final String pesan;
  final bool _salahPengguna;

  @override
  Widget build(BuildContext context) {
    final latar = _salahPengguna
        ? const Color(0xFFFEF2F2)
        : const Color(0xFFEFF6FF);
    final border = _salahPengguna
        ? const Color(0xFFFCA5A5)
        : const Color(0xFFBFDBFE);
    final tinta = _salahPengguna
        ? const Color(0xFFDC2626)
        : const Color(0xFF1E40AF);
    final ikon = _salahPengguna
        ? Icons.error_outline_rounded
        : Icons.info_outline_rounded;

    return Container(
      padding: const EdgeInsets.all(14),
      decoration: BoxDecoration(
        color: latar,
        borderRadius: BorderRadius.circular(14),
        border: Border.all(color: border),
      ),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Icon(ikon, size: 18, color: tinta),
          const SizedBox(width: 10),
          Expanded(
            child: Text(
              pesan,
              style: TextStyle(
                fontSize: 12.5,
                fontWeight: FontWeight.w600,
                color: tinta,
                height: 1.35,
              ),
            ),
          ),
        ],
      ),
    );
  }
}
